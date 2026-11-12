using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Models;

namespace VitiSense.Api.Data;

public class VitiSenseDbContext : DbContext
{
    public VitiSenseDbContext(DbContextOptions<VitiSenseDbContext> options) : base(options)
    {
    }

    public DbSet<NodoCampo> Nodos => Set<NodoCampo>();
    public DbSet<LecturaTelemetria> Lecturas => Set<LecturaTelemetria>();
    public DbSet<AlertaPerimetral> Alertas => Set<AlertaPerimetral>();
    public DbSet<ParcelaVinedo> Parcelas => Set<ParcelaVinedo>();
    public DbSet<InsumoAgricola> Insumos => Set<InsumoAgricola>();
    public DbSet<Operario> Operarios => Set<Operario>();
    public DbSet<LaborCampo> Labores => Set<LaborCampo>();
    public DbSet<LoteCosecha> Lotes => Set<LoteCosecha>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Nodos
        modelBuilder.Entity<NodoCampo>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoNodo).IsUnique();

            entity.HasOne(e => e.NodoPadre)
                  .WithMany()
                  .HasForeignKey(e => e.NodoPadreId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.NodoPadreRespaldo)
                  .WithMany()
                  .HasForeignKey(e => e.NodoPadreRespaldoId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // Lecturas Telemetria
        modelBuilder.Entity<LecturaTelemetria>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.NodoId);
            entity.HasIndex(e => e.FechaHoraUtc);

            entity.HasOne(e => e.Nodo)
                  .WithMany(n => n.Lecturas)
                  .HasForeignKey(e => e.NodoId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Alertas Perimetrales
        modelBuilder.Entity<AlertaPerimetral>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.MensajeIdUnico).IsUnique();
            entity.HasIndex(e => e.FechaHoraUtc);

            entity.HasOne(e => e.NodoOrigen)
                  .WithMany(n => n.Alertas)
                  .HasForeignKey(e => e.NodoOrigenId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Parcelas
        modelBuilder.Entity<ParcelaVinedo>(entity =>
        {
            entity.HasKey(e => e.Id);
        });

        // Insumos
        modelBuilder.Entity<InsumoAgricola>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CostoUnitarioBob).HasPrecision(18, 2);
        });

        // Operarios
        modelBuilder.Entity<Operario>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Ci).IsUnique();
        });

        // Labores
        modelBuilder.Entity<LaborCampo>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CostoTotalBob).HasPrecision(18, 2);

            entity.HasOne(e => e.Parcela)
                  .WithMany(p => p.Labores)
                  .HasForeignKey(e => e.ParcelaId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Operario)
                  .WithMany(o => o.Labores)
                  .HasForeignKey(e => e.OperarioId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.Insumo)
                  .WithMany()
                  .HasForeignKey(e => e.InsumoId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Lotes Cosecha
        modelBuilder.Entity<LoteCosecha>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoLote).IsUnique();

            entity.HasOne(e => e.Parcela)
                  .WithMany(p => p.Lotes)
                  .HasForeignKey(e => e.ParcelaId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
