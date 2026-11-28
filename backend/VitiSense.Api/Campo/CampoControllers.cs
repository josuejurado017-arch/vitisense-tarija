using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Campo;

[ApiController, Route("api/campo/admin"), AllowAnonymous, ManageCampo]
public class CampoAdminController(VitiSenseDbContext db, CampoAccess access, LinkService links, NotificationService notifications, IOptions<TelegramOptions> options, TelegramRuntime runtime, IConfiguration configuration) : ControllerBase
{
    private async Task<CampoActor> Admin() { var actor = await access.FromPrincipal(User); actor.DemandAdmin(); return actor; }
    [HttpGet("estado")]
    public async Task<IActionResult> Status() {
        await Admin(); var observed = runtime.Read();
        return Ok(new { telegramActivo = observed.Estado == "Conectado" && observed.ReceptorActivo,
            estado = observed.Estado, modo = options.Value.Mode, bot = options.Value.BotUsername,
            botEsperado = configuration["Telegram:BotUsername"] ?? "",
            tokenConfigurado = !string.IsNullOrWhiteSpace(options.Value.Token),
            transporte = options.Value.Simulado ? "Simulado (sin red)" : "API real de Telegram",
            observed.CredencialesValidadas, observed.ReceptorActivo, observed.Simulado,
            observed.UltimoPollingUtc, observed.UltimoMensajeUtc, observed.ActualizadoUtc,
            enlaceWebValido = options.Value.PublicUrlValid, diagnostico = observed.Diagnostico, farmbox = "Opcional; no requerido",
            configuracion = new { token = TelegramRuntime.Source(configuration,"Telegram:Token"),
                modo = TelegramRuntime.Source(configuration,"Telegram:Mode"), simulado = TelegramRuntime.Source(configuration,"Telegram:Simulado"),
                precedencia = "Argumentos > entorno > secretos de desarrollo > appsettings del entorno > appsettings.json. Un valor vacio tambien prevalece." } });
    }

    [HttpGet("operarios")]
    public async Task<IActionResult> List([FromQuery] int pagina = 0)
    {
        await Admin();
        var ops = await db.Operarios.IgnoreQueryFilters().Include(o => o.Usuario).OrderBy(o => o.Id).Skip(Math.Max(0, pagina) * 100).Take(100).ToListAsync();
        var ids = ops.Select(o => o.Id).ToArray();
        var assignments = await db.OperarioParcelas.Where(x => ids.Contains(x.OperarioId)).ToListAsync();
        var bindings = await db.TelegramVinculos.Where(v => ids.Contains(v.OperarioId) && v.Activo).Select(v => v.OperarioId).ToArrayAsync();
        var pending = await db.TelegramInvitaciones.Where(i => ids.Contains(i.OperarioId) && !i.Revocada && i.UsadaUtc == null && i.VenceUtc > DateTime.UtcNow).Select(i => i.OperarioId).ToArrayAsync();
        return Ok(ops.Select(o => new { o.Id, o.Nombre, o.Ci, o.Cargo, o.UsuarioId, Cuenta = o.Usuario?.Email, o.Telefono, o.TelefonoActualizadoPor, o.TelefonoActualizadoUtc, o.FincaId, o.ParcelaId,
            ParcelaIds = assignments.Where(x => x.OperarioId == o.Id).Select(x => x.ParcelaId), o.Activo, Telegram = bindings.Contains(o.Id) ? "Vinculado" : pending.Contains(o.Id) ? "Pendiente" : "Sin vincular" }));
    }
    public record PhoneDto(string Telefono);
    [HttpPut("operarios/{id}/telefono")]
    public async Task<IActionResult> Phone(int id, PhoneDto dto) { await links.SetPhone(await Admin(), id, dto.Telefono); return Ok(new { mensaje = "Celular guardado. Si cambio, debes generar una nueva invitacion." }); }
    [HttpPost("operarios/{id}/invitacion")]
    public async Task<IActionResult> Invite(int id) => Ok(await links.Invite(await Admin(), id));
    [HttpPost("operarios/{id}/revocar")]
    public async Task<IActionResult> Revoke(int id)
    {
        var actor = await Admin(); await using var tx = await db.Database.BeginTransactionAsync(); await access.LockOperario(id);
        await links.Revoke(id); access.Audit(actor, "TelegramRevocado", "Vinculo e invitaciones revocados", id); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok();
    }
    public record ActiveDto(bool Activo);
    [HttpPut("operarios/{id}/estado")]
    public async Task<IActionResult> Active(int id, ActiveDto dto)
    {
        var actor = await Admin(); await using var tx = await db.Database.BeginTransactionAsync(); await access.LockOperario(id);
        var op = await db.Operarios.IgnoreQueryFilters().Include(o => o.Usuario).FirstOrDefaultAsync(o => o.Id == id) ?? throw new CampoException("Operario no encontrado.", 404);
        op.Activo = dto.Activo; if (op.Usuario != null) op.Usuario.Activo = dto.Activo;
        if (!dto.Activo) await links.Revoke(id);
        access.Audit(actor, dto.Activo ? "OperarioActivado" : "OperarioDesactivado", "Estado actualizado", id);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok();
    }
    public record AssignmentDto(int FincaId, int[] ParcelaIds);
    [HttpPut("operarios/{id}/asignacion")]
    public async Task<IActionResult> Assign(int id, AssignmentDto dto)
    {
        var actor = await Admin(); var ids = (dto.ParcelaIds ?? []).Distinct().ToArray();
        if (ids.Length > 200 || !await db.Fincas.AnyAsync(f => f.Id == dto.FincaId) || await db.Parcelas.CountAsync(p => ids.Contains(p.Id) && p.FincaId == dto.FincaId) != ids.Length) throw new CampoException("Las parcelas deben pertenecer a la finca seleccionada.");
        await using var tx = await db.Database.BeginTransactionAsync(); await access.LockOperario(id);
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id) ?? throw new CampoException("Operario no encontrado.", 404);
        var previous = await db.OperarioParcelas.Where(x => x.OperarioId == id).Select(x => x.ParcelaId).ToArrayAsync();
        access.Audit(actor, "AsignacionCambiada", JsonSerializer.Serialize(new { anterior = new { op.FincaId, op.ParcelaId, parcelas = previous }, nueva = dto }), id);
        await db.OperarioParcelas.Where(x => x.OperarioId == id).ExecuteDeleteAsync();
        db.OperarioParcelas.AddRange(ids.Select(p => new OperarioParcela { OperarioId = id, ParcelaId = p }));
        op.FincaId = dto.FincaId; op.ParcelaId = ids.Length == 1 ? ids[0] : null;
        await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok();
    }
    [HttpPost("operarios/{id}/prueba")]
    public async Task<IActionResult> Test(int id)
    {
        var actor = await Admin(); var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id && o.Activo) ?? throw new CampoException("Operario no activo.");
        var link = await db.TelegramVinculos.FirstOrDefaultAsync(v => v.OperarioId == op.Id && v.Activo) ?? throw new CampoException("Activa Telegram con su invitacion primero.", 409);
        await notifications.Queue(link, "prueba:" + Guid.NewGuid(), "🔔 Mensaje de prueba del encargado. Pulsa Recibi el aviso.");
        access.Audit(actor, "PruebaTelegramEncolada", "No implica recepcion humana", id); await db.SaveChangesAsync();
        return Accepted(new { mensaje = "Prueba en cola. No se considera recibida hasta que el operario confirme.", telegramActivo = runtime.Read().Estado == "Conectado" });
    }
    [HttpGet("auditoria")]
    public async Task<IActionResult> Audit([FromQuery] int? operarioId = null)
    { await Admin(); return Ok(await db.CampoAuditoria.Where(a => !operarioId.HasValue || a.OperarioId == operarioId).OrderByDescending(a => a.FechaUtc).Take(200).ToListAsync()); }
    [HttpGet("notificaciones")]
    public async Task<IActionResult> Notices()
    { await Admin(); return Ok(await db.TelegramSalidas.OrderByDescending(n => n.CreadaUtc).Take(100).Select(n => new { n.Id, n.OperarioId, n.Estado, n.Intentos, n.CreadaUtc, n.EnviadaUtc, n.RecibidaUtc }).ToListAsync()); }
}

[ApiController, Route("api/campo"), Authorize]
public class CampoController(VitiSenseDbContext db, CampoAccess access, TrabajoService works, BitacoraService log, IOptions<TelegramOptions> options) : ControllerBase
{
    private Task<CampoActor> Actor() => access.FromPrincipal(User);
    [HttpGet("enlaces")]
    public async Task<IActionResult> Links()
    {
        await Actor(); // identidad y permisos comprobados; nunca se devuelven tokens ni JWT en la URL.
        var bot = options.Value.BotUsername.Trim().TrimStart('@');
        var validBot = System.Text.RegularExpressions.Regex.IsMatch(bot, @"^[A-Za-z0-9_]{5,32}bot$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return Ok(new {
            telegram = validBot ? $"https://t.me/{bot}" : "",
            web = options.Value.PublicUrlValid ? options.Value.PublicWebUrl.TrimEnd('/') + "/campo" : "",
            mensaje = validBot ? "Abre el bot desde tu celular. Pide tu enlace personal al encargado." : "El encargado aun no configuro el bot o la direccion publica."
        });
    }
    [HttpGet("resumen")]
    public async Task<IActionResult> Summary()
    {
        var actor = await Actor(); var allowed = actor.Admin ? await db.Parcelas.IgnoreQueryFilters().Select(p => p.Id).ToArrayAsync() : actor.Parcelas;
        var parcels = await db.Parcelas.IgnoreQueryFilters().Where(p => allowed.Contains(p.Id)).OrderBy(p => p.Nombre).ToListAsync();
        var incidents = await db.IncidenciasCampo.Where(i => allowed.Contains(i.ParcelaId)).OrderByDescending(i => i.FechaRegistroUtc).Take(100).ToListAsync();
        var ids = incidents.Select(i => i.Id).ToArray();
        var proposals = await db.PropuestasCampo.Where(p => ids.Contains(p.IncidenciaId)).OrderByDescending(p => p.FechaUtc).ToListAsync();
        var work = await db.TrabajosCampo.Where(w => allowed.Contains(w.ParcelaId) && (actor.Admin || w.OperarioId == actor.OperarioId)).OrderByDescending(w => w.FinUtc).Take(100).ToListAsync();
        var wids = work.Select(w => w.Id).ToArray(); var consumption = await db.ConsumosCampo.Where(c => wids.Contains(c.TrabajoId)).ToListAsync();
        var products = await db.Insumos.OrderBy(p => p.Nombre).Select(p => new { p.Id, p.Nombre, p.Unidad, p.StockActual }).ToListAsync();
        var samples = await db.MuestrasSuelo.Where(s => allowed.Contains(s.ParcelaId)).OrderByDescending(s => s.FechaTomaUtc).Take(100).ToListAsync();
        var authors = incidents.Select(i => i.UsuarioId).Concat(proposals.Select(p => p.UsuarioId)).Concat(work.Select(w => w.UsuarioId)).Distinct().ToArray();
        var people = await db.Usuarios.Where(u => authors.Contains(u.Id)).Select(u => new { u.Id, u.NombreCompleto }).ToListAsync();
        return Ok(new { parcelas = parcels, incidencias = incidents, propuestas = proposals, trabajos = work, autores = people,
            consumos = consumption.Select(c => new { c.Id, c.TrabajoId, c.InsumoId, c.Cantidad, c.Unidad, c.Almacen, c.LoteInventario, CostoUnitarioBob = actor.Admin ? c.CostoUnitarioBob : 0m }),
            movimientos = await db.MovimientosCampo.Where(m => wids.Contains(m.TrabajoId)).OrderBy(m => m.FechaUtc).ToListAsync(),
            insumos = products, muestras = samples,
            adjuntos = await db.AdjuntosCampo.Where(a => allowed.Contains(a.ParcelaId)).OrderByDescending(a => a.FechaUtc).Take(200).Select(a => new { a.Id, a.IncidenciaId, a.TrabajoId, a.MuestraId, a.Nombre, a.Estado, a.Mime }).ToListAsync(),
            actualizadoUtc = DateTime.UtcNow });
    }
    [HttpPost("incidencias")]
    public async Task<IActionResult> Report(IncidenciaCommand dto) => StatusCode(201, await log.Report(await Actor(), dto));
    public record TextDto(string Descripcion);
    [HttpPost("incidencias/{id}/propuestas")]
    public async Task<IActionResult> Propose(int id, TextDto dto) => StatusCode(201, await log.Propose(await Actor(), id, dto.Descripcion));
    public record AuthorizeDto(int OperarioId, string Actividad);
    [HttpPost("propuestas/{id}/autorizar"), ManageCampo]
    public async Task<IActionResult> Authorize(int id, AuthorizeDto dto) => Ok(await log.Authorize(await Actor(), id, dto.OperarioId, dto.Actividad));
    [HttpPost("ordenes/{id}/empezar")]
    public async Task<IActionResult> Start(int id) => Ok(await works.Start(await Actor(), id));
    [HttpPost("trabajos")]
    public async Task<IActionResult> Complete(TrabajoCommand dto) => Ok(await works.Complete(await Actor(), dto));
    public record VerifyDto(string Resultado, bool Conforme);
    [HttpPost("trabajos/{id}/verificar"), ManageCampo]
    public async Task<IActionResult> Verify(int id, VerifyDto dto) { await log.Verify(await Actor(), id, dto.Resultado, dto.Conforme); return Ok(); }
    public record ReturnDto(Guid Idempotencia, string Cantidad, string Motivo);
    [HttpPost("consumos/{id}/devolucion"), ManageCampo]
    public async Task<IActionResult> Return(int id, ReturnDto dto) { await works.Return(await Actor(), id, dto.Idempotencia, dto.Cantidad, dto.Motivo); return Ok(); }
    [HttpPost("adjuntos"), RequestSizeLimit(5_500_000)]
    // IFormFile se enlaza desde el formulario por convencion; [FromForm] explicito rompe Swagger.
    public async Task<IActionResult> Upload(IFormFile archivo, [FromForm] int? incidenciaId, [FromForm] int? trabajoId, [FromForm] int? muestraId)
    {
        if (archivo.Length > 5_242_880) throw new CampoException("El archivo supera 5 MB.");
        using var stream = new MemoryStream(); await archivo.CopyToAsync(stream);
        var item = await log.Attach(await Actor(), incidenciaId, trabajoId, muestraId, stream.ToArray(), archivo.FileName);
        return Ok(new { item.Id, item.Estado });
    }
    [HttpGet("adjuntos/{id:guid}")]
    public async Task<IActionResult> File(Guid id)
    {
        var actor = await Actor(); var file = await db.AdjuntosCampo.FindAsync(id) ?? throw new CampoException("Archivo no encontrado.", 404); actor.Demand(file.ParcelaId);
        if (file.Estado != "Disponible" || file.Contenido == null) throw new CampoException("Archivo pendiente o rechazado.", 409);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, no-store";
        return base.File(file.Contenido, file.Mime, file.Nombre);
    }
    public record SampleDto(int ParcelaId, int? LoteCosechaId, DateTime FechaTomaUtc, decimal? ProfundidadCm, JsonElement Resultados, double? Latitud, double? Longitud);
    [HttpPost("muestras")]
    public async Task<IActionResult> Sample(SampleDto dto)
    {
        var actor = await Actor(); actor.Demand(dto.ParcelaId); await log.ValidateLot(dto.ParcelaId, dto.LoteCosechaId);
        if (!await db.Parcelas.IgnoreQueryFilters().AnyAsync(p => p.Id == dto.ParcelaId) || dto.FechaTomaUtc == default || dto.ProfundidadCm is < 0 or > 1000 || dto.Resultados.ValueKind != JsonValueKind.Array || dto.Resultados.GetArrayLength() > 100 || dto.Resultados.GetRawText().Length > 32000) throw new CampoException("Revisa parcela, fecha, profundidad y resultados del informe.");
        foreach (var result in dto.Resultados.EnumerateArray())
        { if (!result.TryGetProperty("parametro", out var p) || p.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(p.GetString())) throw new CampoException("Cada resultado debe indicar su parametro, sin deducir nutrientes desde fotos o sensores."); }
        var sample = new MuestraSueloCampo { ParcelaId = dto.ParcelaId, LoteCosechaId = dto.LoteCosechaId, UsuarioId = actor.UsuarioId, FechaTomaUtc = dto.FechaTomaUtc.ToUniversalTime(), ProfundidadCm = dto.ProfundidadCm, Resultados = dto.Resultados.GetRawText(), Latitud = dto.Latitud, Longitud = dto.Longitud };
        db.MuestrasSuelo.Add(sample); access.Audit(actor, "MuestraRegistrada", "Pendiente de revision agronomica"); await db.SaveChangesAsync(); return StatusCode(201, sample);
    }
    [HttpPost("muestras/{id}/revisar"), ManageCampo]
    public async Task<IActionResult> Review(int id, TextDto dto)
    { var actor = await Actor(); actor.DemandAdmin(); CampoValidation.Text(dto.Descripcion); var sample = await db.MuestrasSuelo.FindAsync(id) ?? throw new CampoException("Muestra no encontrada.", 404); sample.Estado = "Revisada"; sample.RevisorId = actor.UsuarioId; sample.RevisadaUtc = DateTime.UtcNow; access.Audit(actor, "MuestraRevisada", $"Muestra {id}: {dto.Descripcion}"); await db.SaveChangesAsync(); return Ok(); }
    public record GeoDto(JsonElement GeoJson, bool Verificado, string Fuente);
    [HttpPut("parcelas/{id}/geografia"), ManageCampo]
    public async Task<IActionResult> Geography(int id, GeoDto dto)
    {
        var actor = await Actor(); actor.DemandAdmin(); CampoValidation.Text(dto.Fuente, 300);
        var geometry = dto.GeoJson;
        if (geometry.GetRawText().Length > 500_000 || !dto.Verificado) throw new CampoException("Confirma la fuente y verificacion de los limites reales.");
        if (geometry.TryGetProperty("type", out var type) && type.GetString() == "Feature") geometry = geometry.GetProperty("geometry");
        if (!geometry.TryGetProperty("type", out type) || type.GetString() is not ("Polygon" or "MultiPolygon") || !geometry.TryGetProperty("coordinates", out var coords)) throw new CampoException("Usa GeoJSON Polygon o MultiPolygon con longitud y latitud reales.");
        ValidateCoordinates(coords);
        var parcel = await db.Parcelas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id) ?? throw new CampoException("Parcela no encontrada.", 404);
        parcel.GeoJson = dto.GeoJson.GetRawText(); parcel.GeografiaVerificadaUtc = DateTime.UtcNow;
        access.Audit(actor, "LimitesVerificados", $"Parcela {id}; fuente: {dto.Fuente}"); await db.SaveChangesAsync(); return Ok();
    }
    private static void ValidateCoordinates(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Array || node.GetArrayLength() == 0) throw new CampoException("Coordenadas incompletas.");
        if (node[0].ValueKind == JsonValueKind.Number)
        { if (node.GetArrayLength() < 2 || !node[0].TryGetDouble(out var lon) || !node[1].TryGetDouble(out var lat) || !double.IsFinite(lon) || !double.IsFinite(lat) || lon is < -180 or > 180 || lat is < -90 or > 90) throw new CampoException("Coordenadas fuera de rango."); }
        else foreach (var child in node.EnumerateArray()) ValidateCoordinates(child);
    }
    [HttpGet("mapa")]
    public async Task<IActionResult> Map()
    {
        var actor = await Actor(); var ids = actor.Admin ? await db.Parcelas.IgnoreQueryFilters().Select(p => p.Id).ToArrayAsync() : actor.Parcelas;
        return Ok(new {
            parcelas = await db.Parcelas.IgnoreQueryFilters().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Nombre, p.GeoJson, p.GeografiaVerificadaUtc }).ToListAsync(),
            sensores = await db.Nodos.IgnoreQueryFilters().Where(n => n.ParcelaId.HasValue && ids.Contains(n.ParcelaId.Value) && n.GeografiaVerificada).Select(n => new { n.Id, n.CodigoNodo, n.ParcelaId, n.Latitud, n.Longitud }).ToListAsync(),
            problemas = await db.IncidenciasCampo.Where(i => ids.Contains(i.ParcelaId) && i.UbicacionVerificada).Select(i => new { i.Id, i.Codigo, i.ParcelaId, i.Latitud, i.Longitud }).ToListAsync(),
            muestras = await db.MuestrasSuelo.Where(s => ids.Contains(s.ParcelaId) && s.UbicacionVerificada).Select(s => new { s.Id, s.ParcelaId, s.Latitud, s.Longitud }).ToListAsync(),
            actualizadoUtc = DateTime.UtcNow, aviso = "Solo ubicaciones verificadas. No se usan coordenadas X/Z del 3D." });
    }
}

[ApiController, Route("api/telegram/webhook"), AllowAnonymous]
public class TelegramWebhookController(IOptions<TelegramOptions> options, TelegramUpdateHandler handler) : ControllerBase
{
    [HttpPost, RequestSizeLimit(524_288)]
    public async Task<IActionResult> Receive([FromBody] JsonNode update)
    {
        var config = options.Value; var received = Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString();
        if (!config.Enabled || config.Mode != "Webhook" || config.WebhookSecret.Length < 32 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(config.WebhookSecret), Encoding.UTF8.GetBytes(received))) return StatusCode(403);
        await handler.Handle(update); return Ok();
    }
}
