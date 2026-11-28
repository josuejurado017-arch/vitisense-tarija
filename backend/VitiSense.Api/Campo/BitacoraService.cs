using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Campo;
public class IncidenciaCommand
{
    public Guid Idempotencia { get; set; }
    public int ParcelaId { get; set; }
    public int? LoteCosechaId { get; set; }
    public int? OrdenId { get; set; }
    public int? OperarioId { get; set; }
    public string Categoria { get; set; } = "Otro";
    public string Descripcion { get; set; } = "";
    public string Prioridad { get; set; } = "Normal";
    public DateTime? FechaHechoUtc { get; set; }
    public double? Latitud { get; set; }
    public double? Longitud { get; set; }
}

public class BitacoraService(VitiSenseDbContext db, CampoAccess access)
{
    public async Task<IncidenciaCampo> Report(CampoActor actor, IncidenciaCommand command)
    {
        actor.Demand(command.ParcelaId); CampoValidation.Text(command.Descripcion);
        if (command.Idempotencia == Guid.Empty) throw new CampoException("Falta confirmar el aviso.");
        if (!new[] { "Fuga", "Riego", "Cultivo", "Suelo", "Otro" }.Contains(command.Categoria)) throw new CampoException("Elige un tipo de problema valido.");
        if (!new[] { "Normal", "Alta", "Urgente" }.Contains(command.Prioridad)) throw new CampoException("Prioridad no valida.");
        if (command.Latitud.HasValue != command.Longitud.HasValue || command.Latitud is < -90 or > 90 || command.Longitud is < -180 or > 180) throw new CampoException("Ubicacion no valida.");
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        var key = "incidencia:" + command.Idempotencia;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))");
        var previous = await db.IncidenciasCampo.FirstOrDefaultAsync(i => i.Idempotencia == command.Idempotencia);
        if (previous != null) { actor.Demand(previous.ParcelaId); if (!actor.Admin && previous.UsuarioId != actor.UsuarioId) throw new CampoException("Aviso no autorizado.", 403); if (tx != null) await tx.CommitAsync(); return previous; }
        var parcela = await db.Parcelas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == command.ParcelaId) ?? throw new CampoException("Parcela no encontrada.", 404);
        await ValidateLot(parcela.Id, command.LoteCosechaId);
        if (command.OrdenId.HasValue && !await db.OrdenesTrabajo.IgnoreQueryFilters().AnyAsync(o => o.Id == command.OrdenId && o.ParcelaId == parcela.Id && (actor.Admin || o.OperarioAsignadoId == actor.OperarioId))) throw new CampoException("La orden no corresponde a tu parcela o asignacion.");
        var opId = actor.Admin ? command.OperarioId : actor.OperarioId;
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == opId && o.Activo) ?? throw new CampoException("Selecciona el operario que reporta.");
        var incident = new IncidenciaCampo { Idempotencia = command.Idempotencia, ParcelaId = parcela.Id, FincaId = parcela.FincaId, LoteCosechaId = command.LoteCosechaId, OrdenId = command.OrdenId, OperarioId = op.Id, UsuarioId = actor.UsuarioId, Categoria = command.Categoria, Descripcion = command.Descripcion.Trim(), Prioridad = command.Prioridad, FechaHechoUtc = command.FechaHechoUtc?.ToUniversalTime() ?? DateTime.UtcNow, Latitud = command.Latitud, Longitud = command.Longitud };
        db.IncidenciasCampo.Add(incident); access.Audit(actor, "ProblemaReportado", incident.Codigo, op.Id);
        await db.SaveChangesAsync(); if (tx != null) await tx.CommitAsync(); return incident;
    }
    public async Task ValidateLot(int parcelaId, int? loteId)
    {
        if (loteId.HasValue && !await db.Lotes.IgnoreQueryFilters().AnyAsync(l => l.Id == loteId && l.ParcelaId == parcelaId)) throw new CampoException("El lote de cosecha no pertenece a esa parcela.");
    }
    public async Task<IncidenciaCampo> Incident(CampoActor actor, int id)
    {
        var incident = await db.IncidenciasCampo.FindAsync(id) ?? throw new CampoException("Problema no encontrado.", 404);
        actor.Demand(incident.ParcelaId); return incident;
    }
    public async Task<PropuestaCampo> Propose(CampoActor actor, int incidentId, string description)
    {
        await Incident(actor, incidentId); CampoValidation.Text(description);
        var proposal = new PropuestaCampo { IncidenciaId = incidentId, UsuarioId = actor.UsuarioId, OperarioId = actor.OperarioId, Origen = actor.Admin ? "Encargado" : "Operario", Descripcion = description.Trim() };
        db.PropuestasCampo.Add(proposal); access.Audit(actor, "SolucionPropuesta", $"Incidencia {incidentId}: pendiente de revision");
        await db.SaveChangesAsync(); return proposal;
    }
    public async Task<OrdenTrabajo> Authorize(CampoActor actor, int proposalId, int operarioId, string actividad)
    {
        actor.DemandAdmin(); CampoValidation.Text(actividad, 200);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"PropuestasCampo\" WHERE \"Id\"={proposalId} FOR UPDATE");
        var proposal = await db.PropuestasCampo.FindAsync(proposalId) ?? throw new CampoException("Propuesta no encontrada.", 404);
        if (proposal.Estado == "Autorizada") return await db.OrdenesTrabajo.IgnoreQueryFilters().FirstAsync(o => o.PropuestaId == proposal.Id);
        var incident = await Incident(actor, proposal.IncidenciaId);
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == operarioId && o.Activo && o.UsuarioId != null) ?? throw new CampoException("Selecciona un operario activo con cuenta.");
        var executor = await access.FromUser(op.UsuarioId!.Value); executor.Demand(incident.ParcelaId);
        proposal.Estado = "Autorizada"; proposal.AprobadorId = actor.UsuarioId; proposal.AprobadaUtc = DateTime.UtcNow;
        incident.Estado = "SolucionAutorizada"; incident.ResponsableId = actor.UsuarioId;
        var order = new OrdenTrabajo { CodigoOrden = "OT-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), ParcelaId = incident.ParcelaId, OperarioAsignadoId = operarioId, TipoLabor = actividad, DescripcionTarea = proposal.Descripcion, IncidenciaId = incident.Id, PropuestaId = proposal.Id, FirmaAutorizacion = "USR-" + actor.UsuarioId, Origen = "IncidenciaAutorizada" };
        db.OrdenesTrabajo.Add(order); access.Audit(actor, "SolucionAutorizada", $"Propuesta {proposalId}; orden {order.CodigoOrden}");
        await db.SaveChangesAsync(); await tx.CommitAsync(); return order;
    }
    public async Task Verify(CampoActor actor, int trabajoId, string resultado, bool conforme)
    {
        actor.DemandAdmin(); CampoValidation.Text(resultado);
        await using var tx = await db.Database.BeginTransactionAsync();
        var work = await db.TrabajosCampo.FindAsync(trabajoId) ?? throw new CampoException("Trabajo no encontrado.", 404);
        work.Verificacion = conforme ? "Conforme" : "RequiereRevision"; work.VerificadorId = actor.UsuarioId; work.VerificadaUtc = DateTime.UtcNow;
        if (work.IncidenciaId.HasValue) (await db.IncidenciasCampo.FirstAsync(i => i.Id == work.IncidenciaId)).Estado = conforme ? "Verificada" : "EnRevision";
        access.Audit(actor, "ResultadoVerificado", $"Trabajo {trabajoId}: {work.Verificacion}. {resultado}");
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }
    public static string ValidateFile(byte[] bytes)
    {
        if (bytes.Length is < 4 or > 5_242_880) throw new CampoException("El archivo debe ocupar como maximo 5 MB.");
        if (bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return "image/jpeg";
        if (bytes.Length > 8 && bytes.AsSpan(0,8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})) return "image/png";
        if (bytes.AsSpan(0,4).SequenceEqual("%PDF"u8)) return "application/pdf";
        throw new CampoException("Solo se aceptan fotos JPG/PNG e informes PDF.");
    }
    public async Task<AdjuntoCampo> Attach(CampoActor actor, int? incidentId, int? trabajoId, int? muestraId, byte[] data, string name)
    {
        var targets = (incidentId.HasValue ? 1 : 0) + (trabajoId.HasValue ? 1 : 0) + (muestraId.HasValue ? 1 : 0);
        if (targets != 1) throw new CampoException("Selecciona un solo reporte, trabajo o muestra.");
        int parcelaId;
        if (incidentId.HasValue) parcelaId = (await Incident(actor, incidentId.Value)).ParcelaId;
        else if (trabajoId.HasValue)
        {
            var work = await db.TrabajosCampo.FindAsync(trabajoId.Value) ?? throw new CampoException("Trabajo no encontrado.", 404);
            if (!actor.Admin && work.OperarioId != actor.OperarioId) throw new CampoException("No puedes adjuntar fotos a ese trabajo.", 403);
            parcelaId = work.ParcelaId;
        }
        else parcelaId = (await db.MuestrasSuelo.FindAsync(muestraId!.Value) ?? throw new CampoException("Muestra no encontrada.", 404)).ParcelaId;
        actor.Demand(parcelaId);
        var file = new AdjuntoCampo { ParcelaId = parcelaId, UsuarioId = actor.UsuarioId, IncidenciaId = incidentId, TrabajoId = trabajoId, MuestraId = muestraId, Nombre = Path.GetFileName(name)[..Math.Min(Path.GetFileName(name).Length, 120)], Mime = ValidateFile(data), Contenido = data, Estado = "Disponible" };
        db.AdjuntosCampo.Add(file); access.Audit(actor, "EvidenciaAdjunta", file.Id.ToString()); await db.SaveChangesAsync(); return file;
    }
}
