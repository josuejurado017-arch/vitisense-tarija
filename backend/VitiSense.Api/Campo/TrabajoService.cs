using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Campo;

public record MaterialInput(int InsumoId, string Cantidad, string Unidad);
public class TrabajoCommand
{
    public Guid Idempotencia { get; set; }
    public int? OrdenId { get; set; }
    public int ParcelaId { get; set; }
    public int? OperarioId { get; set; }
    public int? IncidenciaId { get; set; }
    public int? PropuestaId { get; set; }
    public string Actividad { get; set; } = "Trabajo de campo";
    public string Observaciones { get; set; } = "";
    public string Resultado { get; set; } = "Trabajo finalizado, pendiente de verificar";
    public double Horas { get; set; } = 1;
    public List<MaterialInput> Materiales { get; set; } = [];
}

public class TrabajoService(VitiSenseDbContext db, CampoAccess access)
{
    public async Task<OrdenTrabajo> Start(CampoActor actor, int id)
    {
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        if (actor.OperarioId.HasValue) { await access.LockOperario(actor.OperarioId.Value); actor = await access.FromUser(actor.UsuarioId); }
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"OrdenesTrabajo\" WHERE \"Id\"={id} FOR UPDATE");
        var order = await db.OrdenesTrabajo.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id) ?? throw new CampoException("No encuentro ese trabajo.", 404);
        actor.Demand(order.ParcelaId);
        if (!actor.Admin && order.OperarioAsignadoId != actor.OperarioId) throw new CampoException("Ese trabajo esta asignado a otra persona.", 403);
        if (order.Estado == "Completada") throw new CampoException("Ese trabajo ya esta terminado.", 409);
        order.Estado = "EnProgreso"; order.FechaInicioUtc ??= DateTime.UtcNow;
        access.Audit(actor, "TrabajoEmpezado", $"Orden {id}");
        await db.SaveChangesAsync(); if (tx != null) await tx.CommitAsync();
        return order;
    }

    public async Task<TrabajoCampo> Complete(CampoActor actor, TrabajoCommand command)
    {
        if (command.Idempotencia == Guid.Empty) throw new CampoException("Falta la confirmacion del trabajo. Vuelve a intentarlo desde el formulario.", 428);
        if (command.Materiales.Count > 30) throw new CampoException("Registra como maximo 30 materiales por trabajo.");
        if (!double.IsFinite(command.Horas) || command.Horas <= 0 || command.Horas > 744) throw new CampoException("Revisa las horas trabajadas.");
        CampoValidation.Text(command.Actividad, 200); CampoValidation.Text(command.Resultado);
        if (command.Observaciones.Length > 4000) throw new CampoException("La observacion es demasiado larga.");
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        if (actor.OperarioId.HasValue) { await access.LockOperario(actor.OperarioId.Value); actor = await access.FromUser(actor.UsuarioId); }
        var key = "trabajo:" + command.Idempotencia;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))");
        var previous = await db.TrabajosCampo.FirstOrDefaultAsync(t => t.Idempotencia == command.Idempotencia);
        if (previous != null)
        {
            if ((!actor.Admin && previous.UsuarioId != actor.UsuarioId) || previous.OrdenId != command.OrdenId) throw new CampoException("Confirmacion no valida.", 409);
            actor.Demand(previous.ParcelaId); if (tx != null) await tx.CommitAsync(); return previous;
        }
        OrdenTrabajo? order = null;
        if (command.OrdenId.HasValue)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"OrdenesTrabajo\" WHERE \"Id\"={command.OrdenId.Value} FOR UPDATE");
            order = await db.OrdenesTrabajo.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == command.OrdenId) ?? throw new CampoException("Trabajo no encontrado.", 404);
            actor.Demand(order.ParcelaId);
            if (!actor.Admin && order.OperarioAsignadoId != actor.OperarioId) throw new CampoException("Ese trabajo no esta asignado a ti.", 403);
            if (order.Estado == "Completada")
            {
                previous = await db.TrabajosCampo.FirstOrDefaultAsync(t => t.OrdenId == order.Id);
                if (previous == null) throw new CampoException("Este trabajo ya estaba completado en la bitacora anterior.", 409);
                if (tx != null) await tx.CommitAsync(); return previous;
            }
            command.ParcelaId = order.ParcelaId; command.OperarioId = order.OperarioAsignadoId;
            command.IncidenciaId = order.IncidenciaId; command.PropuestaId = order.PropuestaId;
        }
        actor.Demand(command.ParcelaId);
        var parcela = await db.Parcelas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == command.ParcelaId) ?? throw new CampoException("Parcela no encontrada.", 404);
        var opId = actor.Admin ? command.OperarioId : actor.OperarioId;
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == opId && o.Activo) ?? throw new CampoException("Elige un operario activo.");
        if (op.UsuarioId.HasValue)
        {
            var executor = await access.FromUser(op.UsuarioId.Value); executor.Demand(parcela.Id);
        }
        else if (op.FincaId.HasValue && (op.FincaId != parcela.FincaId || (op.ParcelaId.HasValue && op.ParcelaId != parcela.Id))) throw new CampoException("El operario no esta asignado a esa parcela.");
        if (command.IncidenciaId.HasValue)
        {
            var incident = await db.IncidenciasCampo.FindAsync(command.IncidenciaId.Value) ?? throw new CampoException("Problema no encontrado.", 404);
            if (incident.ParcelaId != parcela.Id) throw new CampoException("La incidencia no pertenece a la parcela del trabajo.");
            var proposal = await db.PropuestasCampo.FirstOrDefaultAsync(p => p.Id == command.PropuestaId && p.IncidenciaId == incident.Id && p.Estado == "Autorizada");
            if (proposal == null) throw new CampoException("El encargado debe autorizar una solucion antes de registrar su ejecucion.", 409);
        }
        var materials = command.Materiales.Select(m => (m.InsumoId, Cantidad: CampoValidation.Quantity(m.Cantidad), Unidad: m.Unidad.Trim())).ToList();
        var products = new Dictionary<int, InsumoAgricola>();
        foreach (var group in materials.GroupBy(m => m.InsumoId).OrderBy(g => g.Key))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Insumos\" WHERE \"Id\"={group.Key} FOR UPDATE");
            var product = await db.Insumos.FirstOrDefaultAsync(i => i.Id == group.Key) ?? throw new CampoException("Uno de los materiales ya no existe.");
            if (group.Any(m => !string.Equals(m.Unidad, product.Unidad, StringComparison.OrdinalIgnoreCase))) throw new CampoException($"La unidad de {product.Nombre} debe ser {product.Unidad}.");
            if ((decimal)product.StockActual < group.Sum(m => m.Cantidad)) throw new CampoException($"No alcanza el material {product.Nombre}. No se guardo ni desconto nada.", 409);
            products.Add(product.Id, product);
        }
        decimal cost = materials.Sum(m => m.Cantidad * products[m.InsumoId].CostoUnitarioBob);
        var firstMaterial = materials.FirstOrDefault();
        var labor = new LaborCampo { ParcelaId = parcela.Id, OperarioId = op.Id, UsuarioId = actor.UsuarioId, TipoLabor = command.Actividad.Trim(), FechaUtc = DateTime.UtcNow, Horas = command.Horas, CostoTotalBob = cost, Notas = command.Observaciones,
            InsumoId = firstMaterial.InsumoId is > 0 ? firstMaterial.InsumoId : null,
            CantidadUsada = firstMaterial.Cantidad is > 0 ? (double)firstMaterial.Cantidad : 0 };
        db.Labores.Add(labor); await db.SaveChangesAsync();
        var work = new TrabajoCampo { Idempotencia = command.Idempotencia, LaborId = labor.Id, ParcelaId = parcela.Id, OrdenId = order?.Id, IncidenciaId = command.IncidenciaId, PropuestaId = command.PropuestaId, OperarioId = op.Id, UsuarioId = actor.UsuarioId, Actividad = labor.TipoLabor, Observaciones = command.Observaciones, Resultado = command.Resultado, InicioUtc = order?.FechaInicioUtc ?? DateTime.UtcNow.AddHours(-command.Horas) };
        db.TrabajosCampo.Add(work); await db.SaveChangesAsync();
        foreach (var m in materials)
        {
            var product = products[m.InsumoId];
            product.StockActual = (double)((decimal)product.StockActual - m.Cantidad);
            var consumed = new ConsumoCampo { TrabajoId = work.Id, InsumoId = product.Id, Cantidad = m.Cantidad, Unidad = product.Unidad, CostoUnitarioBob = product.CostoUnitarioBob };
            db.ConsumosCampo.Add(consumed); await db.SaveChangesAsync();
            db.MovimientosCampo.Add(new MovimientoCampo { Idempotencia = Guid.NewGuid(), ConsumoId = consumed.Id, InsumoId = product.Id, TrabajoId = work.Id, OperarioId = op.Id, UsuarioId = actor.UsuarioId, Delta = -m.Cantidad });
        }
        if (order != null) { order.Estado = "Completada"; order.FechaCompletadaUtc = work.FinUtc; order.UsuarioCompletadoId = actor.UsuarioId; }
        access.Audit(actor, "TrabajoEjecutado", $"Trabajo {work.Id}; pendiente de verificacion, sin modificar mediciones.", op.Id);
        // Ninguna lectura, bateria o alerta se modifica como supuesto efecto de la labor.
        await db.SaveChangesAsync(); if (tx != null) await tx.CommitAsync();
        return work;
    }

    public async Task Return(CampoActor actor, int consumoId, Guid key, string cantidad, string reason)
    {
        actor.DemandAdmin(); CampoValidation.Text(reason); var qty = CampoValidation.Quantity(cantidad);
        if (key == Guid.Empty) throw new CampoException("Falta confirmacion de la devolucion.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"ConsumosCampo\" WHERE \"Id\"={consumoId} FOR UPDATE");
        if (await db.MovimientosCampo.AnyAsync(m => m.Idempotencia == key)) { await tx.CommitAsync(); return; }
        var consumption = await db.ConsumosCampo.FindAsync(consumoId) ?? throw new CampoException("Consumo no encontrado.", 404);
        var returned = await db.MovimientosCampo.Where(m => m.ConsumoId == consumoId && m.Delta > 0).SumAsync(m => m.Delta);
        if (returned + qty > consumption.Cantidad) throw new CampoException("La devolucion supera lo utilizado.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Insumos\" WHERE \"Id\"={consumption.InsumoId} FOR UPDATE");
        var product = await db.Insumos.FirstAsync(p => p.Id == consumption.InsumoId);
        var work = await db.TrabajosCampo.FindAsync(consumption.TrabajoId) ?? throw new CampoException("Trabajo no encontrado.", 404);
        product.StockActual = (double)((decimal)product.StockActual + qty);
        db.MovimientosCampo.Add(new MovimientoCampo { Idempotencia = key, ConsumoId = consumption.Id, InsumoId = product.Id, TrabajoId = work.Id, OperarioId = work.OperarioId, UsuarioId = actor.UsuarioId, Delta = qty, Motivo = reason });
        access.Audit(actor, "Devolucion", $"Consumo {consumoId}: {qty} {consumption.Unidad}. {reason}");
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }
}
