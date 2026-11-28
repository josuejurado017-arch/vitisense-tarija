using Microsoft.EntityFrameworkCore;

namespace VitiSense.Api.Data;

public static class TelemetriaSchema
{
    // Columnas opcionales del enlace live de hardware; no alteran lecturas existentes.
    public static async Task ApplyAsync(VitiSenseDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Lecturas" ADD COLUMN IF NOT EXISTS "HumedadSueloCrudaPct" double precision;
            ALTER TABLE "Lecturas" ADD COLUMN IF NOT EXISTS "SueloRawAdc" integer;
            """);
    }
}
