using Microsoft.EntityFrameworkCore;

namespace VitiSense.Api.Data;

public static class TelemetriaSchema
{
    // Columnas opcionales del enlace live de hardware. Los sensores que el nodo fisico no tiene
    // (sonda de suelo, MQ-2, pluviometro, bateria) se guardan como NULL en vez de inventarse.
    public static async Task ApplyAsync(VitiSenseDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Lecturas" ADD COLUMN IF NOT EXISTS "HumedadSueloCrudaPct" double precision;
            ALTER TABLE "Lecturas" ADD COLUMN IF NOT EXISTS "SueloRawAdc" integer;
            ALTER TABLE "Lecturas" ALTER COLUMN "TemperaturaSueloC" DROP NOT NULL;
            ALTER TABLE "Lecturas" ALTER COLUMN "GasHumoPpm" DROP NOT NULL;
            ALTER TABLE "Lecturas" ALTER COLUMN "LluviaMm" DROP NOT NULL;
            ALTER TABLE "Lecturas" ALTER COLUMN "VoltajeBateria" DROP NOT NULL;
            ALTER TABLE "Labores" ADD COLUMN IF NOT EXISTS "VerificacionSensor" text;
            ALTER TABLE "Labores" ADD COLUMN IF NOT EXISTS "HumedadAntesPct" double precision;
            ALTER TABLE "Labores" ADD COLUMN IF NOT EXISTS "HumedadDespuesPct" double precision;
            ALTER TABLE "Labores" ADD COLUMN IF NOT EXISTS "FechaVerificacionUtc" timestamp with time zone;
            """);
    }
}
