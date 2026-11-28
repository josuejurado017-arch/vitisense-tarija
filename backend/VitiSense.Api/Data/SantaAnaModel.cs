using Microsoft.EntityFrameworkCore;
using VitiSense.Api.SantaAna;
using VitiSense.Api.Models;

namespace VitiSense.Api.Data;
public partial class VitiSenseDbContext
{
    public DbSet<CargoLaboral> Cargos => Set<CargoLaboral>();
    public DbSet<AguaPunto> AguaPuntos => Set<AguaPunto>();
    public DbSet<AguaLectura> AguaLecturas => Set<AguaLectura>();
    public DbSet<PerfilCalidad> PerfilesCalidad => Set<PerfilCalidad>();
    public DbSet<ProduccionCosecha> Producciones => Set<ProduccionCosecha>();
    public DbSet<DestinoCosecha> DestinosCosecha => Set<DestinoCosecha>();
    public DbSet<ControlCalidad> ControlesCalidad => Set<ControlCalidad>();
    public DbSet<EvaluacionCalidad> EvaluacionesCalidad => Set<EvaluacionCalidad>();
    private static void ConfigureSantaAna(ModelBuilder b)
    {
        b.Entity<CargoLaboral>().ToTable("CargosLaborales").HasIndex(x => x.Clave).IsUnique();
        b.Entity<AguaPunto>().ToTable("AguaPuntos").HasIndex(x => new { x.ParcelaId, x.Nombre }).IsUnique();
        b.Entity<AguaPunto>().HasOne<ParcelaVinedo>().WithMany().HasForeignKey(x => x.ParcelaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AguaPunto>().HasOne<NodoCampo>().WithMany().HasForeignKey(x => x.NodoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AguaPunto>().HasIndex(x => x.NodoId).IsUnique().HasFilter("\"NodoId\" IS NOT NULL");
        b.Entity<AguaLectura>().ToTable("AguaLecturas").HasIndex(x => x.Idempotencia).IsUnique();
        b.Entity<AguaLectura>().HasIndex(x => new { x.PuntoId, x.FechaUtc });
        b.Entity<AguaLectura>().HasOne<AguaPunto>().WithMany().HasForeignKey(x => x.PuntoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PerfilCalidad>().ToTable("PerfilesCalidad").HasIndex(x => new { x.Destino, x.Variedad, x.Campania, x.Version }).IsUnique();
        b.Entity<ProduccionCosecha>().ToTable("ProduccionesCosecha").Property(x => x.Id).ValueGeneratedNever();
        b.Entity<ProduccionCosecha>().HasOne<LoteCosecha>().WithMany().HasForeignKey(x => x.Id).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DestinoCosecha>().ToTable("DestinosCosecha").HasIndex(x => new { x.LoteId, x.Codigo }).IsUnique();
        b.Entity<DestinoCosecha>().HasOne<ProduccionCosecha>().WithMany().HasForeignKey(x => x.LoteId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ControlCalidad>().ToTable("ControlesCalidad").HasIndex(x => new { x.DestinoId, x.Parametro, x.FechaUtc });
        b.Entity<ControlCalidad>().HasOne<DestinoCosecha>().WithMany().HasForeignKey(x => x.DestinoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<EvaluacionCalidad>().ToTable("EvaluacionesCalidad").HasIndex(x => new { x.DestinoId, x.FechaUtc });
        b.Entity<EvaluacionCalidad>().HasOne<DestinoCosecha>().WithMany().HasForeignKey(x => x.DestinoId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<EvaluacionCalidad>().HasOne<PerfilCalidad>().WithMany().HasForeignKey(x => x.PerfilId).OnDelete(DeleteBehavior.Restrict);
    }
}
