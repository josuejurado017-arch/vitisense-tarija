using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Campo;
using VitiSense.Api.Models;

namespace VitiSense.Api.Data;
public partial class VitiSenseDbContext
{
    public DbSet<CampoAudit> CampoAuditoria => Set<CampoAudit>();
    public DbSet<OperarioParcela> OperarioParcelas => Set<OperarioParcela>();
    public DbSet<TelegramInvitacion> TelegramInvitaciones => Set<TelegramInvitacion>();
    public DbSet<TelegramVinculo> TelegramVinculos => Set<TelegramVinculo>();
    public DbSet<TelegramConversacion> TelegramConversaciones => Set<TelegramConversacion>();
    public DbSet<TelegramUpdateProcesado> TelegramUpdates => Set<TelegramUpdateProcesado>();
    public DbSet<TelegramCursor> TelegramCursores => Set<TelegramCursor>();
    public DbSet<TelegramSalida> TelegramSalidas => Set<TelegramSalida>();
    public DbSet<IncidenciaCampo> IncidenciasCampo => Set<IncidenciaCampo>();
    public DbSet<PropuestaCampo> PropuestasCampo => Set<PropuestaCampo>();
    public DbSet<TrabajoCampo> TrabajosCampo => Set<TrabajoCampo>();
    public DbSet<ConsumoCampo> ConsumosCampo => Set<ConsumoCampo>();
    public DbSet<MovimientoCampo> MovimientosCampo => Set<MovimientoCampo>();
    public DbSet<AdjuntoCampo> AdjuntosCampo => Set<AdjuntoCampo>();
    public DbSet<MuestraSueloCampo> MuestrasSuelo => Set<MuestraSueloCampo>();

    private void ConfigureCampo(ModelBuilder b)
    {
        b.Entity<CampoAudit>().ToTable("CampoAuditoria").HasIndex(x => x.FechaUtc);
        b.Entity<CampoAudit>().HasIndex(x => new { x.OperarioId, x.FechaUtc });
        b.Entity<OperarioParcela>().ToTable("OperarioParcelas").HasKey(x => new { x.OperarioId, x.ParcelaId });
        b.Entity<OperarioParcela>().HasOne<Operario>().WithMany().HasForeignKey(x => x.OperarioId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<OperarioParcela>().HasOne<ParcelaVinedo>().WithMany().HasForeignKey(x => x.ParcelaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TelegramInvitacion>().ToTable("TelegramInvitaciones").HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<TelegramInvitacion>().HasIndex(x => new { x.OperarioId, x.VenceUtc });
        b.Entity<TelegramInvitacion>().HasOne<Operario>().WithMany().HasForeignKey(x => x.OperarioId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TelegramVinculo>().ToTable("TelegramVinculos").HasIndex(x => x.TelegramUserId).IsUnique().HasFilter("\"Activo\" = true");
        b.Entity<TelegramVinculo>().HasIndex(x => x.OperarioId).IsUnique().HasFilter("\"Activo\" = true");
        b.Entity<TelegramVinculo>().HasIndex(x => x.TelegramChatId).IsUnique().HasFilter("\"Activo\" = true");
        b.Entity<TelegramVinculo>().HasOne<Operario>().WithMany().HasForeignKey(x => x.OperarioId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TelegramVinculo>().HasOne<UsuarioSistema>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TelegramConversacion>().ToTable("TelegramConversaciones");
        b.Entity<TelegramConversacion>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<TelegramUpdateProcesado>().ToTable("TelegramUpdates").Property(x => x.Id).ValueGeneratedNever();
        b.Entity<TelegramCursor>().ToTable("TelegramCursores");
        b.Entity<TelegramSalida>().ToTable("TelegramSalidas").HasIndex(x => x.Clave).IsUnique();
        b.Entity<TelegramSalida>().HasIndex(x => new { x.Estado, x.ProximoUtc });
        b.Entity<IncidenciaCampo>().ToTable("IncidenciasCampo").HasIndex(x => x.Codigo).IsUnique();
        b.Entity<IncidenciaCampo>().HasIndex(x => x.Idempotencia).IsUnique();
        b.Entity<IncidenciaCampo>().HasIndex(x => new { x.ParcelaId, x.Estado, x.FechaRegistroUtc });
        b.Entity<IncidenciaCampo>().HasIndex(x => x.OperarioId);
        b.Entity<IncidenciaCampo>().HasOne<ParcelaVinedo>().WithMany().HasForeignKey(x => x.ParcelaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<IncidenciaCampo>().HasOne<LoteCosecha>().WithMany().HasForeignKey(x => x.LoteCosechaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<IncidenciaCampo>().HasOne<OrdenTrabajo>().WithMany().HasForeignKey(x => x.OrdenId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PropuestaCampo>().ToTable("PropuestasCampo").HasIndex(x => x.IncidenciaId);
        b.Entity<PropuestaCampo>().HasOne<IncidenciaCampo>().WithMany().HasForeignKey(x => x.IncidenciaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TrabajoCampo>().ToTable("TrabajosCampo").HasIndex(x => x.Idempotencia).IsUnique();
        b.Entity<TrabajoCampo>().HasIndex(x => x.OrdenId).IsUnique();
        b.Entity<TrabajoCampo>().HasIndex(x => new { x.OperarioId, x.FinUtc });
        b.Entity<TrabajoCampo>().HasOne<LaborCampo>().WithMany().HasForeignKey(x => x.LaborId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TrabajoCampo>().HasOne<IncidenciaCampo>().WithMany().HasForeignKey(x => x.IncidenciaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TrabajoCampo>().HasOne<PropuestaCampo>().WithMany().HasForeignKey(x => x.PropuestaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ConsumoCampo>().ToTable("ConsumosCampo");
        b.Entity<ConsumoCampo>().HasOne<TrabajoCampo>().WithMany().HasForeignKey(x => x.TrabajoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ConsumoCampo>().HasOne<InsumoAgricola>().WithMany().HasForeignKey(x => x.InsumoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ConsumoCampo>().Property(x => x.Cantidad).HasPrecision(18, 3);
        b.Entity<ConsumoCampo>().Property(x => x.CostoUnitarioBob).HasPrecision(18, 2);
        b.Entity<MovimientoCampo>().ToTable("MovimientosCampo").HasIndex(x => x.Idempotencia).IsUnique();
        b.Entity<MovimientoCampo>().HasOne<ConsumoCampo>().WithMany().HasForeignKey(x => x.ConsumoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MovimientoCampo>().HasIndex(x => new { x.InsumoId, x.FechaUtc });
        b.Entity<MovimientoCampo>().Property(x => x.Delta).HasPrecision(18, 3);
        b.Entity<AdjuntoCampo>().ToTable("AdjuntosCampo");
        b.Entity<AdjuntoCampo>().HasOne<IncidenciaCampo>().WithMany().HasForeignKey(x => x.IncidenciaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AdjuntoCampo>().HasOne<TrabajoCampo>().WithMany().HasForeignKey(x => x.TrabajoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AdjuntoCampo>().HasOne<MuestraSueloCampo>().WithMany().HasForeignKey(x => x.MuestraId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AdjuntoCampo>().HasIndex(x => new { x.Estado, x.FechaUtc });
        b.Entity<MuestraSueloCampo>().ToTable("MuestrasSuelo").HasIndex(x => new { x.ParcelaId, x.FechaTomaUtc });
        b.Entity<MuestraSueloCampo>().HasOne<ParcelaVinedo>().WithMany().HasForeignKey(x => x.ParcelaId).OnDelete(DeleteBehavior.Restrict);
    }
}
