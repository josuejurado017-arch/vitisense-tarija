using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;
using System.ComponentModel.DataAnnotations;
using Npgsql;
using System.Text;
using VitiSense.Api.Campo;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ParcelasController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public ParcelasController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var query = _context.Parcelas.AsNoTracking().AsQueryable();
        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(p => p.FincaId == fincaId.Value);
        }

        var parcelas = await query
            .OrderBy(p => p.Id)
            .ToListAsync();

        return Ok(parcelas);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public Task<IActionResult> Create([FromBody] ParcelaUpsertDto dto) => GuardarParcela(null, dto);

    [HttpPut("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public Task<IActionResult> Update(int id, [FromBody] ParcelaUpsertDto dto) => GuardarParcela(id, dto);

    private async Task<IActionResult> GuardarParcela(int? id, ParcelaUpsertDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.VariedadUva)
            || !double.IsFinite(dto.Hectareas) || !double.IsFinite(dto.UmbralHumedadMinPct))
            return BadRequest(new { mensaje = "Nombre, variedad y valores numericos validos son obligatorios." });

        await using var transaction = await _context.Database.BeginTransactionAsync();
        // Serializar cambios de superficie de una finca para no sobreasignarla con peticiones simultaneas.
        await _context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Fincas\" WHERE \"Id\" = {dto.FincaId} FOR UPDATE");
        var finca = await _context.Fincas.FindAsync(dto.FincaId);
        if (finca == null) return NotFound(new { mensaje = "La finca no existe." });
        var parcela = id.HasValue ? await _context.Parcelas.FindAsync(id.Value) : new ParcelaVinedo { FincaId = dto.FincaId };
        if (parcela == null) return NotFound(new { mensaje = "La parcela no existe." });
        if (parcela.FincaId != dto.FincaId) return BadRequest(new { mensaje = "No se puede trasladar una parcela a otra finca." });
        var nombre = dto.Nombre.Trim();
        if (await _context.Parcelas.AnyAsync(p => p.FincaId == dto.FincaId && p.Id != (id ?? 0) && p.Nombre.ToUpper() == nombre.ToUpper()))
            return Conflict(new { mensaje = "Ya existe una parcela con ese nombre en esta finca." });
        var ocupadas = await _context.Parcelas.Where(p => p.FincaId == dto.FincaId && p.Id != (id ?? 0)).SumAsync(p => p.Hectareas);
        if (ocupadas + dto.Hectareas > finca.SuperficieHa + 0.000001)
            return BadRequest(new { mensaje = $"Superficie disponible: {Math.Max(0, finca.SuperficieHa - ocupadas):0.##} ha. Reduce otra parcela antes de agregar superficie." });
        parcela.Nombre = nombre;
        parcela.VariedadUva = dto.VariedadUva.Trim();
        parcela.Hectareas = dto.Hectareas;
        parcela.UmbralHumedadMinPct = dto.UmbralHumedadMinPct;
        if (!id.HasValue) _context.Parcelas.Add(parcela);
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return id.HasValue ? Ok(parcela) : CreatedAtAction(nameof(GetAll), new { fincaId = dto.FincaId }, parcela);
    }

    [HttpPut("{id}/umbral")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> ActualizarUmbral(int id, [FromBody] ActualizarUmbralDto dto)
    {
        var parcela = await _context.Parcelas.FindAsync(id);
        if (parcela == null)
        {
            return NotFound(new { mensaje = $"Parcela con ID {id} no encontrada." });
        }

        parcela.UmbralHumedadMinPct = Math.Clamp(dto.UmbralHumedadMinPct, 10.0, 90.0);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"Umbral de humedad de {parcela.Nombre} actualizado a {parcela.UmbralHumedadMinPct}%.",
            parcelaId = parcela.Id,
            umbralHumedadMinPct = parcela.UmbralHumedadMinPct
        });
    }
}

public class ActualizarUmbralDto
{
    [Range(10, 90)]
    public double UmbralHumedadMinPct { get; set; }
}

public class ParcelaUpsertDto
{
    [Range(1, int.MaxValue)] public int FincaId { get; set; }
    [Required, StringLength(200)] public string Nombre { get; set; } = string.Empty;
    [Required, StringLength(100)] public string VariedadUva { get; set; } = string.Empty;
    [Range(0.01, 500)] public double Hectareas { get; set; }
    [Range(10, 90)] public double UmbralHumedadMinPct { get; set; }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OperariosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public OperariosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var puedeVerTelefono = User.IsInRole(RolesUsuario.AdminEnologoBodega) || User.IsInRole(RolesUsuario.SoporteIoTVitiSense);
        var query = _context.Operarios.AsQueryable();
        if (fincaId.HasValue) query = query.Where(o => o.FincaId == fincaId || o.FincaId == null);
        var operarios = await query
            .AsNoTracking()
            .OrderBy(o => o.Nombre)
            .Select(o => new {
                o.Id, o.Nombre, o.Ci, o.Cargo, o.FincaId, o.ParcelaId, o.UsuarioId,
                Telefono = puedeVerTelefono ? o.Telefono : null,
                FincaNombre = o.Finca != null ? o.Finca.Nombre : null,
                ParcelaNombre = o.Parcela != null ? o.Parcela.Nombre : null,
                Email = o.Usuario != null ? o.Usuario.Email : null,
                TieneCuenta = o.UsuarioId != null
            })
            .ToListAsync();

        return Ok(operarios);
    }

    [HttpPost, AllowAnonymous, ManageCampo]
    public Task<IActionResult> Create([FromBody] OperarioUpsertDto dto) => GuardarOperario(null, dto);

    [HttpPut("{id}"), AllowAnonymous, ManageCampo]
    public Task<IActionResult> Update(int id, [FromBody] OperarioUpsertDto dto) => GuardarOperario(id, dto);

    private async Task<IActionResult> GuardarOperario(int? id, OperarioUpsertDto dto)
    {
        var actor = await HttpContext.RequestServices.GetRequiredService<CampoAccess>().FromPrincipal(User);
        actor.DemandAdmin();
        // Validar antes de guardar cuentas o asignaciones. Null conserva el valor anterior;
        // una cadena vacia permite dejarlo sin celular y revoca cualquier vinculo previo.
        if (!string.IsNullOrWhiteSpace(dto.Telefono))
        {
            try
            {
                if (!dto.Telefono.TrimStart().StartsWith('+')) throw new CampoException("Incluye el prefijo internacional, por ejemplo +591.");
                dto.Telefono = CampoValidation.NormalizePhone(dto.Telefono);
            }
            catch (CampoException ex) { return BadRequest(new { campo = "telefono", mensaje = ex.Message }); }
        }
        await using var tx = await _context.Database.BeginTransactionAsync();
        if (string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.Ci) || string.IsNullOrWhiteSpace(dto.Cargo))
            return BadRequest(new { mensaje = "Nombre, CI y cargo del operario son obligatorios." });
        var existing = id.HasValue
            ? await _context.Operarios.Include(o => o.Usuario).FirstOrDefaultAsync(o => o.Id == id)
            : new Operario();
        if (existing == null) return NotFound(new { mensaje = "El operario no existe." });
        var cargoKey = VitiSense.Api.SantaAna.SantaAnaController.Clave(dto.Cargo);
        var cargo = await _context.Cargos.FirstOrDefaultAsync(c => c.Clave == cargoKey && c.Activo);
        if (cargo == null && existing.Cargo != dto.Cargo) return BadRequest(new { mensaje = "Elige un cargo activo del catalogo." });
        var ci = dto.Ci.Trim().ToUpperInvariant();
        if (await _context.Operarios.AnyAsync(o => o.Ci.ToUpper() == ci && o.Id != (id ?? 0)))
            return Conflict(new { mensaje = "Ya existe un operario con ese CI." });
        if (dto.FincaId.HasValue && !await _context.Fincas.AnyAsync(f => f.Id == dto.FincaId))
            return BadRequest(new { mensaje = "La finca seleccionada no existe." });
        if (dto.ParcelaId.HasValue && !await _context.Parcelas.AnyAsync(p => p.Id == dto.ParcelaId && p.FincaId == dto.FincaId))
            return BadRequest(new { mensaje = "La parcela debe pertenecer a la finca seleccionada." });
        var parcelaIds = dto.ParcelaIds?.Distinct().ToArray();
        if (parcelaIds != null && (parcelaIds.Length is < 1 or > 200 || await _context.Parcelas.CountAsync(p => parcelaIds.Contains(p.Id) && p.FincaId == dto.FincaId) != parcelaIds.Length))
            return BadRequest(new { mensaje = "Asigna parcelas de la misma finca." });
        if ((dto.CrearCuenta || existing.UsuarioId.HasValue) && !dto.FincaId.HasValue)
            return BadRequest(new { mensaje = "Una cuenta de campo necesita una finca asignada." });
        if (!dto.CrearCuenta && existing.Usuario == null && (!string.IsNullOrWhiteSpace(dto.Email) || !string.IsNullOrEmpty(dto.Password)))
            return BadRequest(new { mensaje = "Activa la opcion de crear cuenta para registrar credenciales." });
        if (dto.CrearCuenta || existing.Usuario != null)
        {
            var email = dto.Email?.Trim().ToLowerInvariant() ?? existing.Usuario?.Email;
            if (string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email))
                return BadRequest(new { mensaje = "Ingresa un correo electronico valido." });
            if (await _context.Usuarios.AnyAsync(u => u.Email.ToLower() == email && u.Id != (existing.UsuarioId ?? 0)))
                return Conflict(new { mensaje = "Ese correo ya pertenece a otra cuenta." });
            if (existing.Usuario == null && string.IsNullOrEmpty(dto.Password))
                return BadRequest(new { mensaje = "La cuenta nueva requiere una contrasena de al menos 10 caracteres." });
            if (!string.IsNullOrEmpty(dto.Password) && (dto.Password.Length < 10 || Encoding.UTF8.GetByteCount(dto.Password) > 72))
                return BadRequest(new { mensaje = "La contrasena debe tener al menos 10 caracteres y no superar 72 bytes." });
            existing.Usuario ??= new UsuarioSistema { Rol = RolesUsuario.OperarioCampo, Activo = true };
            existing.Usuario.Email = email;
            existing.Usuario.NombreCompleto = dto.Nombre.Trim();
            if (!string.IsNullOrEmpty(dto.Password)) existing.Usuario.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);
        }
        existing.Nombre = dto.Nombre.Trim();
        existing.Ci = ci;
        existing.Cargo = cargo?.Nombre ?? dto.Cargo.Trim();
        if (id.HasValue && (existing.FincaId != dto.FincaId || existing.ParcelaId != dto.ParcelaId))
        {
            await _context.OperarioParcelas.Where(x => x.OperarioId == id).ExecuteDeleteAsync();
            HttpContext.RequestServices.GetRequiredService<CampoAccess>().Audit(actor, "AsignacionCambiada", $"Operario {id}: finca {dto.FincaId}, parcela {dto.ParcelaId}", id);
        }
        existing.FincaId = dto.FincaId;
        existing.ParcelaId = dto.ParcelaId;
        if (!id.HasValue) _context.Operarios.Add(existing);
        try
        {
            // EF guarda la cuenta y el operario en una sola transaccion; nunca queda una cuenta huerfana.
            await _context.SaveChangesAsync();
            if (parcelaIds != null) {
                await _context.OperarioParcelas.Where(x => x.OperarioId == existing.Id).ExecuteDeleteAsync();
                _context.OperarioParcelas.AddRange(parcelaIds.Select(p => new OperarioParcela { OperarioId = existing.Id, ParcelaId = p }));
                HttpContext.RequestServices.GetRequiredService<CampoAccess>().Audit(actor,"AsignacionCambiada",$"Operario {existing.Id}: parcelas {string.Join(',',parcelaIds)}",existing.Id);
            }
            if (dto.Telefono != null)
            {
                var links = HttpContext.RequestServices.GetRequiredService<LinkService>();
                if (string.IsNullOrWhiteSpace(dto.Telefono))
                {
                    await HttpContext.RequestServices.GetRequiredService<CampoAccess>().LockOperario(existing.Id);
                    if (existing.Telefono != null)
                    {
                        await links.Revoke(existing.Id);
                        existing.Telefono = null;
                        existing.TelefonoActualizadoPor = actor.UsuarioId;
                        existing.TelefonoActualizadoUtc = DateTime.UtcNow;
                        HttpContext.RequestServices.GetRequiredService<CampoAccess>().Audit(actor, "TelefonoCambiado", "Celular eliminado; requiere nueva activacion", existing.Id);
                    }
                }
                else
                {
                    try { await links.SetPhone(actor, existing.Id, dto.Telefono); }
                    catch (CampoException ex) { return StatusCode(ex.Status, new { campo = "telefono", mensaje = ex.Message }); }
                }
            }
            HttpContext.RequestServices.GetRequiredService<CampoAccess>().Audit(actor, "OperarioGuardado", $"Operario {existing.Id}; cargo laboral sin cambio de rol", existing.Id);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { mensaje = "El CI o correo ya esta registrado. Actualiza la lista e intenta de nuevo." });
        }
        return id.HasValue ? Ok(existing) : CreatedAtAction(nameof(GetAll), new { id = existing.Id }, existing);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _context.Operarios.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Operario con ID {id} no encontrado." });
        }

        var tieneLabores = await _context.Labores.AnyAsync(l => l.OperarioId == id)
            || await _context.OrdenesTrabajo.AnyAsync(o => o.OperarioAsignadoId == id);
        if (tieneLabores)
        {
            return Conflict(new { mensaje = $"No se puede eliminar a {existing.Nombre} porque tiene labores registradas en bitácora auditada." });
        }

        if (existing.UsuarioId.HasValue)
        {
            var usuario = await _context.Usuarios.FindAsync(existing.UsuarioId.Value);
            if (usuario != null) usuario.Activo = false;
        }
        existing.Activo = false;
        await HttpContext.RequestServices.GetRequiredService<LinkService>().Revoke(existing.Id);
        await _context.SaveChangesAsync();
        return Ok(new { mensaje = $"Operario {existing.Nombre} eliminado." });
    }
}

public class OperarioUpsertDto
{
    public string? Telefono { get; set; }
    public int[]? ParcelaIds { get; set; }
    [Required, StringLength(200)] public string Nombre { get; set; } = string.Empty;
    [Required, StringLength(50)] public string Ci { get; set; } = string.Empty;
    [Required, StringLength(100)] public string Cargo { get; set; } = string.Empty;
    [Range(1, int.MaxValue)] public int? FincaId { get; set; }
    [Range(1, int.MaxValue)] public int? ParcelaId { get; set; }
    public bool CrearCuenta { get; set; }
    [StringLength(150)] public string? Email { get; set; }
    public string? Password { get; set; }
}
