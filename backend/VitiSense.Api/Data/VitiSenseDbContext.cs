using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Models;

namespace VitiSense.Api.Data;

public partial class VitiSenseDbContext : DbContext
{
    private readonly CampoScope _campo;
    public bool CampoRestringido => _campo.Restringido;
    public int? CampoOperarioId => _campo.OperarioId;
    public int? CampoFincaId => _campo.FincaId;
    public int? CampoParcelaId => _campo.ParcelaId;
    public int[] CampoParcelas => _campo.ParcelaIds;
    public bool CampoTodasParcelas => false; // Sin asignacion explicita no significa acceso a toda la finca.

    public VitiSenseDbContext(DbContextOptions<VitiSenseDbContext> options, CampoScope campo) : base(options)
    {
        _campo = campo;
    }

    public DbSet<UsuarioSistema> Usuarios => Set<UsuarioSistema>();
    public DbSet<FincaVinedo> Fincas => Set<FincaVinedo>();
    public DbSet<GatewayDispositivo> Gateways => Set<GatewayDispositivo>();
    public DbSet<NodoCampo> Nodos => Set<NodoCampo>();
    public DbSet<LecturaTelemetria> Lecturas => Set<LecturaTelemetria>();
    public DbSet<AlertaPerimetral> Alertas => Set<AlertaPerimetral>();
    public DbSet<ParcelaVinedo> Parcelas => Set<ParcelaVinedo>();
    public DbSet<InsumoAgricola> Insumos => Set<InsumoAgricola>();
    public DbSet<Operario> Operarios => Set<Operario>();
    public DbSet<LaborCampo> Labores => Set<LaborCampo>();
    public DbSet<LoteCosecha> Lotes => Set<LoteCosecha>();
    public DbSet<RecomendacionIa> RecomendacionesIa => Set<RecomendacionIa>();
    public DbSet<OrdenTrabajo> OrdenesTrabajo => Set<OrdenTrabajo>();
    public DbSet<TicketSoporteHardware> TicketsSoporte => Set<TicketSoporteHardware>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ConfigureCampo(modelBuilder);
        ConfigureSantaAna(modelBuilder);

        // Usuarios
        modelBuilder.Entity<UsuarioSistema>(entity =>
        {
            entity.ToTable("UsuariosSistema");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Email).IsUnique();
        });

        // Gateways de Hardware
        modelBuilder.Entity<GatewayDispositivo>(entity =>
        {
            entity.ToTable("GatewaysDispositivos");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoGateway).IsUnique();
        });

        // Fincas / Vinedos Multi-Finca
        modelBuilder.Entity<FincaVinedo>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || e.Id == CampoFincaId);
            entity.ToTable("Fincas");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Codigo).IsUnique();
        });

        // Nodos
        modelBuilder.Entity<NodoCampo>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.FincaId == CampoFincaId && (CampoTodasParcelas || e.ParcelaId == CampoParcelaId || (e.ParcelaId.HasValue && CampoParcelas.Contains(e.ParcelaId.Value)) || e.NivelCascada == 0)));
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoNodo).IsUnique();

            entity.HasOne(e => e.Finca)
                  .WithMany(f => f.Nodos)
                  .HasForeignKey(e => e.FincaId)
                  .OnDelete(DeleteBehavior.Cascade);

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
            entity.HasQueryFilter(e => !CampoRestringido || (e.Nodo != null && e.Nodo.FincaId == CampoFincaId && (CampoTodasParcelas || e.Nodo.ParcelaId == CampoParcelaId || (e.Nodo.ParcelaId.HasValue && CampoParcelas.Contains(e.Nodo.ParcelaId.Value)))));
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
            entity.HasQueryFilter(e => !CampoRestringido || (e.NodoOrigen != null && e.NodoOrigen.FincaId == CampoFincaId && (CampoTodasParcelas || e.NodoOrigen.ParcelaId == CampoParcelaId || (e.NodoOrigen.ParcelaId.HasValue && CampoParcelas.Contains(e.NodoOrigen.ParcelaId.Value)))));
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.MensajeIdUnico).IsUnique();
            entity.HasIndex(e => e.FechaHoraUtc);

            entity.HasOne(e => e.NodoOrigen)
                  .WithMany(n => n.Alertas)
                  .HasForeignKey(e => e.NodoOrigenId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.UsuarioAtencion)
                  .WithMany(u => u.AlertasAtendidas)
                  .HasForeignKey(e => e.UsuarioAtencionId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Parcelas
        modelBuilder.Entity<ParcelaVinedo>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.FincaId == CampoFincaId && (CampoTodasParcelas || e.Id == CampoParcelaId || CampoParcelas.Contains(e.Id))));
            entity.HasKey(e => e.Id);

            entity.HasOne(e => e.Finca)
                  .WithMany(f => f.Parcelas)
                  .HasForeignKey(e => e.FincaId)
                  .OnDelete(DeleteBehavior.Cascade);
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
            entity.HasIndex(e => e.UsuarioId).IsUnique();
            entity.HasOne(e => e.Finca).WithMany().HasForeignKey(e => e.FincaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Parcela).WithMany().HasForeignKey(e => e.ParcelaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Usuario).WithMany().HasForeignKey(e => e.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            entity.HasQueryFilter(e => !CampoRestringido || e.Id == CampoOperarioId);
        });

        // Labores
        modelBuilder.Entity<LaborCampo>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.OperarioId == CampoOperarioId && e.Parcela != null && e.Parcela.FincaId == CampoFincaId && (CampoTodasParcelas || e.ParcelaId == CampoParcelaId || CampoParcelas.Contains(e.ParcelaId))));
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

            entity.HasOne(e => e.Usuario)
                  .WithMany(u => u.LaboresRegistradas)
                  .HasForeignKey(e => e.UsuarioId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Lotes Cosecha
        modelBuilder.Entity<LoteCosecha>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.FincaId == CampoFincaId && (CampoTodasParcelas || e.ParcelaId == CampoParcelaId || CampoParcelas.Contains(e.ParcelaId))));
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoLote).IsUnique();

            entity.HasOne(e => e.Finca)
                  .WithMany(f => f.Lotes)
                  .HasForeignKey(e => e.FincaId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Parcela)
                  .WithMany(p => p.Lotes)
                  .HasForeignKey(e => e.ParcelaId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // Recomendaciones IA (Human-in-the-Loop)
        modelBuilder.Entity<RecomendacionIa>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.Parcela != null && e.Parcela.FincaId == CampoFincaId && (CampoTodasParcelas || e.ParcelaId == CampoParcelaId || CampoParcelas.Contains(e.ParcelaId))));
            entity.ToTable("RecomendacionesIa");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.FechaGeneracionUtc);

            entity.HasOne(e => e.Parcela)
                  .WithMany()
                  .HasForeignKey(e => e.ParcelaId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.UsuarioAprobador)
                  .WithMany()
                  .HasForeignKey(e => e.UsuarioAprobadorId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Órdenes de Trabajo (Operarios de Campo)
        modelBuilder.Entity<OrdenTrabajo>(entity =>
        {
            entity.HasQueryFilter(e => !CampoRestringido || (e.OperarioAsignadoId == CampoOperarioId && e.Parcela != null && e.Parcela.FincaId == CampoFincaId && (CampoTodasParcelas || e.ParcelaId == CampoParcelaId || CampoParcelas.Contains(e.ParcelaId))));
            entity.ToTable("OrdenesTrabajo");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoOrden).IsUnique();

            entity.HasOne(e => e.Parcela)
                  .WithMany()
                  .HasForeignKey(e => e.ParcelaId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.OperarioAsignado)
                  .WithMany()
                  .HasForeignKey(e => e.OperarioAsignadoId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.InsumoSugerido)
                  .WithMany()
                  .HasForeignKey(e => e.InsumoSugeridoId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.UsuarioCompletado)
                  .WithMany()
                  .HasForeignKey(e => e.UsuarioCompletadoId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        // Tickets de Soporte de Hardware (Cliente -> Proveedor)
        modelBuilder.Entity<TicketSoporteHardware>(entity =>
        {
            entity.ToTable("TicketsSoporteHardware");
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.CodigoTicket).IsUnique();
            entity.HasIndex(e => e.Estado);
        });
    }
}
