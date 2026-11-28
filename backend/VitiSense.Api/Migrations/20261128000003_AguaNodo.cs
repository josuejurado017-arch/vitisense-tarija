using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VitiSense.Api.Data;
namespace VitiSense.Api.Migrations;
[DbContext(typeof(VitiSenseDbContext)), Migration("20261128000003_AguaNodo")]
public class AguaNodo : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "AguaPuntos" ADD COLUMN IF NOT EXISTS "NodoId" integer REFERENCES "Nodos"("Id") ON DELETE RESTRICT;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_AguaPuntos_NodoId" ON "AguaPuntos"("NodoId") WHERE "NodoId" IS NOT NULL;
        """);
    protected override void Down(MigrationBuilder m) => throw new NotSupportedException("No borrar configuracion auditada.");
}
