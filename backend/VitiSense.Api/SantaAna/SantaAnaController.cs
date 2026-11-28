using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.SantaAna;
[ApiController, Authorize, Route("api/santa-ana")]
public class SantaAnaController(VitiSenseDbContext db, CampoAccess access, SantaAnaService service, IConfiguration config) : ControllerBase
{
    private Task<CampoActor> Actor() => access.FromPrincipal(User);
    private async Task<CampoActor> Admin() { var a = await Actor(); a.DemandAdmin(); return a; }
    public static string Clave(string name) => Regex.Replace(name.Trim(), @"\s+", " ").ToUpperInvariant();
    [HttpGet("contexto")]
    public async Task<IActionResult> Contexto()
    {
        var a = await Actor();
        var finca = await db.Fincas.IgnoreQueryFilters().Where(f => f.Codigo == SantaAnaService.Codigo).Select(f => new { f.Id, f.Nombre, f.Codigo }).SingleOrDefaultAsync();
        if (finca == null) throw new CampoException("Santa Ana no esta registrada con su codigo verificado.",404);
        var parcelas = await db.Parcelas.IgnoreQueryFilters().Where(p => p.FincaId == finca!.Id && (a.Admin || a.Parcelas.Contains(p.Id))).Select(p => new { p.Id, p.Nombre, p.VariedadUva }).ToListAsync();
        var ids = parcelas.Select(p => p.Id).ToArray();
        return Ok(new { finca, parcelas, lotes = await db.Lotes.IgnoreQueryFilters().Where(l => ids.Contains(l.ParcelaId)).ToListAsync(),
            diagnostico = "No existe estado de finca en el modelo. No se modifica ninguna finca.", lluvia = "LluviaMm sin semantica confirmada (mm/mm/h): no se acumula ni se usa como drenaje." });
    }
    [HttpGet("cargos")]
    public async Task<IActionResult> Cargos(string? buscar = null, bool todos = false)
    {
        var a = await Actor(); var term = (buscar ?? "").Trim().ToUpperInvariant();
        return Ok(await db.Cargos.Where(c => (c.Activo || todos && a.Admin) && c.Clave.Contains(term)).OrderBy(c => c.Nombre).ToListAsync());
    }
    public record CargoDto(string Nombre, string? Descripcion, bool Activo = true);
    [HttpPost("cargos"), ManageCampo]
    public async Task<IActionResult> Cargo(CargoDto dto)
    {
        var a = await Admin(); CampoValidation.Text(dto.Nombre, 100); var key = Clave(dto.Nombre);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"cargo:" + key},0))");
        if (await db.Cargos.AnyAsync(c => c.Clave == key)) throw new CampoException("Ese cargo ya existe.", 409);
        var item = new CargoLaboral { Nombre = Regex.Replace(dto.Nombre.Trim(), @"\s+", " "), Clave = key, Descripcion = dto.Descripcion, Activo = dto.Activo };
        db.Cargos.Add(item); access.Audit(a, "CargoCreado", item.Nombre); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(item);
    }
    [HttpPut("cargos/{id}/estado"), ManageCampo]
    public async Task<IActionResult> CargoEstado(int id, CampoAdminController.ActiveDto dto)
    {
        var a = await Admin(); var c = await db.Cargos.FindAsync(id) ?? throw new CampoException("Cargo no encontrado.", 404);
        c.Activo = dto.Activo; access.Audit(a, "CargoEstado", $"Cargo {id}: {dto.Activo}"); await db.SaveChangesAsync(); return Ok(c);
    }
    [HttpGet("agua")]
    public async Task<IActionResult> Agua(int dias = 7) => Ok(await service.Agua(await Actor(), dias));
    public record PuntoDto(int ParcelaId, string Nombre, string Tipo, string Unidad, decimal? Bajo, decimal? Critico,
        int VigenciaMin, decimal? CapacidadLitros, decimal? AreaM2, string? MetodoVolumen, int? NodoId = null);
    [HttpPost("agua/puntos"), ManageCampo]
    public Task<IActionResult> Punto(PuntoDto dto) => GuardarPunto(null, dto);
    [HttpPut("agua/puntos/{id}"), ManageCampo]
    public Task<IActionResult> EditarPunto(int id, PuntoDto dto) => GuardarPunto(id, dto);
    private async Task<IActionResult> GuardarPunto(int? id, PuntoDto dto)
    {
        var a = await Admin(); await service.Parcela(a, dto.ParcelaId); CampoValidation.Text(dto.Nombre, 150);
        if (dto.NodoId.HasValue && (dto.Tipo != "Humedad" || !await db.Nodos.IgnoreQueryFilters().AnyAsync(n => n.Id == dto.NodoId && n.ParcelaId == dto.ParcelaId && n.NivelCascada > 0))) throw new CampoException("El nodo de humedad debe pertenecer a esa parcela.");
        var units = new Dictionary<string,string> { ["Humedad"] = "%", ["Nivel"] = "m", ["Precipitacion"] = "mm", ["CaudalDrenaje"] = "L/h", ["VolumenDrenaje"] = "L", ["AguaAportada"] = "L" };
        if (!units.TryGetValue(dto.Tipo, out var unit) || dto.Unidad != unit || dto.VigenciaMin is < 1 or > 525600
            || dto.Critico < 0 || dto.Bajo < 0 || dto.Critico > dto.Bajo || dto.CapacidadLitros <= 0 || dto.AreaM2 <= 0)
            throw new CampoException("Revisa unidad, limites y vigencia.");
        if (dto.MetodoVolumen != null && (dto.Tipo != "Nivel" || dto.MetodoVolumen != "SeccionConstante" || !dto.AreaM2.HasValue || !dto.CapacidadLitros.HasValue))
            throw new CampoException("El volumen requiere seccion constante documentada, area y capacidad.");
        var p = id.HasValue ? await db.AguaPuntos.FindAsync(id.Value) ?? throw new CampoException("Punto no encontrado.",404) : new AguaPunto();
        if (id.HasValue && (p.ParcelaId != dto.ParcelaId || p.Tipo != dto.Tipo || p.Unidad != dto.Unidad || p.NodoId != dto.NodoId)) throw new CampoException("No se puede trasladar ni cambiar la fuente o unidad de un punto con historial.");
        p.NodoId = dto.NodoId;
        p.ParcelaId = dto.ParcelaId; p.Nombre = dto.Nombre.Trim(); p.Tipo = dto.Tipo; p.Unidad = dto.Unidad; p.Bajo = dto.Bajo; p.Critico = dto.Critico;
        p.VigenciaMin = dto.VigenciaMin; p.CapacidadLitros = dto.CapacidadLitros; p.AreaM2 = dto.AreaM2; p.MetodoVolumen = dto.MetodoVolumen;
        if (!id.HasValue) db.AguaPuntos.Add(p);
        access.Audit(a, "AguaPuntoConfigurado", JsonSerializer.Serialize(dto)); await db.SaveChangesAsync(); return Ok(p);
    }
    public record LecturaDto(Guid Idempotencia, decimal Valor, string Unidad, DateTime FechaUtc, string Metodo, bool Demo = false);
    [HttpPost("agua/puntos/{id}/lecturas"), ManageCampo]
    public async Task<IActionResult> Lectura(int id, LecturaDto dto)
    {
        var a = await Admin(); var p = await db.AguaPuntos.FindAsync(id) ?? throw new CampoException("Punto no encontrado.",404); await service.Parcela(a, p.ParcelaId);
        if (p.NodoId.HasValue) throw new CampoException("El nodo recibe telemetria. Para registro manual crea un punto independiente.");
        if (dto.Idempotencia == Guid.Empty || dto.Valor < 0 || dto.Unidad != p.Unidad || dto.FechaUtc.Kind != DateTimeKind.Utc || dto.FechaUtc > DateTime.UtcNow || p.Tipo == "Humedad" && dto.Valor > 100)
            throw new CampoException("Revisa cantidad, unidad y fecha UTC; cero no significa ausencia.");
        CampoValidation.Text(dto.Metodo, 500);
        if (dto.Demo && !config.GetValue<bool>("ModoDemo:Habilitado")) throw new CampoException("Demostracion no habilitada.",403);
        if (SantaAnaService.Volumen(p, dto.Valor) > p.CapacidadLitros) throw new CampoException("El nivel supera la capacidad configurada.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"agua:" + dto.Idempotencia},0))");
        var previous = await db.AguaLecturas.FirstOrDefaultAsync(r => r.Idempotencia == dto.Idempotencia);
        if (previous != null) { if (previous.PuntoId != id || previous.UsuarioId != a.UsuarioId) throw new CampoException("Confirmacion ajena.",409); return Ok(previous); }
        var r = new AguaLectura { PuntoId = id, Valor = dto.Valor, FechaUtc = dto.FechaUtc, Origen = dto.Demo ? "Simulada" : "Manual", Metodo = dto.Metodo, UsuarioId = a.UsuarioId, Idempotencia = dto.Idempotencia };
        db.AguaLecturas.Add(r); access.Audit(a,"AguaRegistrada",$"Punto {id}: {r.Origen}"); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(r);
    }
    [HttpGet("calidad")]
    public async Task<IActionResult> Calidad()
    {
        var a = await Actor(); var ids = await db.Lotes.IgnoreQueryFilters().Where(l => l.Finca != null && l.Finca.Codigo == SantaAnaService.Codigo && (a.Admin || a.Parcelas.Contains(l.ParcelaId))).Select(l => l.Id).ToArrayAsync();
        var destinos = await db.DestinosCosecha.Where(d => ids.Contains(d.LoteId)).ToListAsync(); var ds = destinos.Select(d => d.Id).ToArray();
        return Ok(new { destinos, perfiles = await db.PerfilesCalidad.OrderBy(p => p.Id).ToListAsync(), controles = await db.ControlesCalidad.Where(c => ds.Contains(c.DestinoId)).OrderByDescending(c => c.FechaUtc).Take(500).ToListAsync(),
            evaluaciones = await db.EvaluacionesCalidad.Where(e => ds.Contains(e.DestinoId)).OrderByDescending(e => e.FechaUtc).Take(100).ToListAsync(), aviso = "Control interno: no certifica calidad oficial ni denominacion de origen." });
    }
    public record PerfilDto(string Destino, string Variedad, string Campania, ReglaCalidad[] Reglas);
    [HttpPost("calidad/perfiles"), ManageCampo]
    public async Task<IActionResult> Perfil(PerfilDto dto)
    {
        var a = await Admin(); if (!SantaAnaService.Destinos.Contains(dto.Destino)) throw new CampoException("Destino no valido.");
        CampoValidation.Text(dto.Variedad,100); CampoValidation.Text(dto.Campania,50);
        if (dto.Reglas.Length is < 1 or > 100 || dto.Reglas.Select(r => Clave(r.Parametro)).Distinct().Count() != dto.Reglas.Length) throw new CampoException("Define reglas sin parametros duplicados.");
        foreach (var r in dto.Reglas) {
            CampoValidation.Text(r.Parametro,100); CampoValidation.Text(r.Metodo,500); CampoValidation.Text(r.Unidad,50); CampoValidation.Text(r.Referencia,2000);
            if (r.VigenciaHoras is < 1 or > 8760 || r.FrecuenciaHoras is < 1 or > 8760 || r.Min > r.Max || r.Esperado == null && !r.Min.HasValue && !r.Max.HasValue || r.Esperado != null && (r.Min.HasValue || r.Max.HasValue)) throw new CampoException("Define condicion y vigencia por parametro.");
            if (r.ResponsableId.HasValue && !await db.Usuarios.AnyAsync(u => u.Id == r.ResponsableId && u.Activo)) throw new CampoException("Responsable no activo.");
        }
        await using var tx = await db.Database.BeginTransactionAsync(); var key = $"perfil:{dto.Destino}:{dto.Variedad}:{dto.Campania}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))");
        var version = (await db.PerfilesCalidad.Where(p => p.Destino == dto.Destino && p.Variedad == dto.Variedad && p.Campania == dto.Campania).MaxAsync(p => (int?)p.Version) ?? 0) + 1;
        var p = new PerfilCalidad { Destino = dto.Destino, Variedad = dto.Variedad, Campania = dto.Campania, Version = version, ReglasJson = JsonSerializer.Serialize(dto.Reglas.Select(r => r with { ResponsableId = r.ResponsableId ?? a.UsuarioId })), CreadorId = a.UsuarioId };
        db.PerfilesCalidad.Add(p); access.Audit(a,"PerfilCreado",key); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(p);
    }
    [HttpPost("calidad/perfiles/{id}/aprobar")]
    [Authorize(Roles = RolesUsuario.AdminEnologoBodega)]
    public async Task<IActionResult> Aprobar(int id)
    {
        var a = await Admin(); var p = await db.PerfilesCalidad.FindAsync(id) ?? throw new CampoException("Perfil no encontrado.",404);
        p.AprobadorId ??= a.UsuarioId; p.AprobadaUtc ??= DateTime.UtcNow; access.Audit(a,"PerfilAprobado",$"Perfil {id} version {p.Version}"); await db.SaveChangesAsync(); return Ok(p);
    }
    public record ProduccionDto(decimal CantidadKg, string Evidencia);
    [HttpPost("calidad/lotes/{id}/produccion"), ManageCampo]
    public async Task<IActionResult> Produccion(int id, ProduccionDto dto)
    {
        var a = await Admin(); await service.Lote(a,id); CampoValidation.Text(dto.Evidencia);
        if (dto.CantidadKg <= 0) throw new CampoException("Cantidad real positiva requerida.");
        await using var tx = await db.Database.BeginTransactionAsync(); await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Lotes\" WHERE \"Id\"={id} FOR UPDATE");
        if (await db.Producciones.AnyAsync(p => p.Id == id)) throw new CampoException("La produccion ya fue declarada; no se duplica.",409);
        db.Producciones.Add(new() { Id = id, CantidadKg = dto.CantidadKg, Evidencia = dto.Evidencia, UsuarioId = a.UsuarioId });
        access.Audit(a,"ProduccionDeclarada",$"Lote {id}: {dto.CantidadKg} kg"); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok();
    }
    public record DestinoDto(string Codigo, string Destino, string Variedad, string Campania, decimal CantidadKg);
    [HttpPost("calidad/lotes/{id}/destinos"), ManageCampo]
    public async Task<IActionResult> SubLote(int id, DestinoDto dto)
    {
        var a = await Admin(); var l = await service.Lote(a,id); var parcela = await service.Parcela(a,l.ParcelaId);
        if (!SantaAnaService.Destinos.Contains(dto.Destino) || dto.CantidadKg <= 0 || dto.Variedad != parcela.VariedadUva) throw new CampoException("Revisa destino, variedad y kg reales.");
        CampoValidation.Text(dto.Codigo,100); CampoValidation.Text(dto.Campania,50);
        await using var tx = await db.Database.BeginTransactionAsync(); await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"ProduccionesCosecha\" WHERE \"Id\"={id} FOR UPDATE");
        var total = await db.Producciones.FindAsync(id) ?? throw new CampoException("Declara la produccion real primero.");
        if (await db.DestinosCosecha.Where(d => d.LoteId == id).SumAsync(d => d.CantidadKg) + dto.CantidadKg > total.CantidadKg) throw new CampoException("Los sublotes superan la produccion original.",409);
        var d = new DestinoCosecha { LoteId = id, Codigo = dto.Codigo.Trim(), Destino = dto.Destino, Variedad = dto.Variedad, Campania = dto.Campania, CantidadKg = dto.CantidadKg, UsuarioId = a.UsuarioId };
        db.DestinosCosecha.Add(d); access.Audit(a,"SubloteCreado",$"Lote {id}: {dto.Codigo}"); await db.SaveChangesAsync(); await tx.CommitAsync(); return Ok(d);
    }
    public record ControlDto(string Parametro, decimal? Valor, string? Texto, string Unidad, string Metodo, string Evidencia, DateTime FechaUtc);
    [HttpPost("calidad/destinos/{id}/controles"), ManageCampo]
    public async Task<IActionResult> Control(int id, ControlDto dto)
    {
        var a = await Admin(); await service.Destino(a,id); CampoValidation.Text(dto.Parametro,100); CampoValidation.Text(dto.Unidad,50); CampoValidation.Text(dto.Metodo,500); CampoValidation.Text(dto.Evidencia);
        if (dto.Valor.HasValue == !string.IsNullOrWhiteSpace(dto.Texto) || dto.FechaUtc.Kind != DateTimeKind.Utc || dto.FechaUtc > DateTime.UtcNow) throw new CampoException("Registra un valor o condicion y su fecha UTC real.");
        var c = new ControlCalidad { DestinoId = id, Parametro = dto.Parametro, Valor = dto.Valor, Texto = dto.Texto, Unidad = dto.Unidad, Metodo = dto.Metodo, Evidencia = dto.Evidencia, FechaUtc = dto.FechaUtc, UsuarioId = a.UsuarioId };
        db.ControlesCalidad.Add(c); access.Audit(a,"ControlRegistrado",$"Sublote {id}: {dto.Parametro}"); await db.SaveChangesAsync(); return Ok(c);
    }
    [HttpPost("calidad/destinos/{id}/evaluar/{perfilId}"), ManageCampo]
    public async Task<IActionResult> Evaluar(int id, int perfilId) => Ok(await service.Evaluar(await Admin(),id,perfilId));
}
