using Microsoft.EntityFrameworkCore;

namespace VitiSense.Api.Data;

public static class CampoSchema
{
    // Migracion aditiva e idempotente para bases existentes (el proyecto usa EnsureCreated).
    public static async Task ApplyAsync(VitiSenseDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "Operarios" ADD COLUMN IF NOT EXISTS "FincaId" integer REFERENCES "Fincas"("Id") ON DELETE RESTRICT;
            ALTER TABLE "Operarios" ADD COLUMN IF NOT EXISTS "ParcelaId" integer REFERENCES "Parcelas"("Id") ON DELETE RESTRICT;
            ALTER TABLE "Operarios" ADD COLUMN IF NOT EXISTS "UsuarioId" integer REFERENCES "UsuariosSistema"("Id") ON DELETE RESTRICT;
            CREATE INDEX IF NOT EXISTS "IX_Operarios_FincaId" ON "Operarios" ("FincaId");
            CREATE INDEX IF NOT EXISTS "IX_Operarios_ParcelaId" ON "Operarios" ("ParcelaId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Operarios_UsuarioId" ON "Operarios" ("UsuarioId");
            """);
        await transaction.CommitAsync();
    }
}
