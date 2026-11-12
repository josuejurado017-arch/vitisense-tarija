using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Npgsql;
using System.Text.Json.Serialization;
using VitiSense.Api.Data;

var options = new WebApplicationOptions
{
    Args = args,
    WebRootPath = "public"
};
var builder = WebApplication.CreateBuilder(options);

// 1. Configuración de Controladores y Serialización JSON
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

// 2. Configuración de CORS Amplio para Desarrollo y Dispositivos de Campo
builder.Services.AddCors(options =>
{
    options.AddPolicy("VitiSenseCorsPolicy", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

// 3. Swagger / OpenAPI con Metadatos Agrotech
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "VitiSense Tarija API",
        Version = "v1",
        Description = "Sistema de Control Interno Vitivinícola y Telemetría ESP32/ESP-NOW en Cascada para el Valle Central de Tarija (Tolomosa / Uriondo).",
        Contact = new OpenApiContact
        {
            Name = "Arquitectura de Software IoT VitiSense",
            Email = "iot@vitisense-tarija.bo"
        }
    });
});

// 4. Configuración Resiliente de Base de Datos (Supabase con Fallback a PostgreSQL Local)
var supabaseConfigConn = builder.Configuration.GetConnectionString("SupabaseConnection") ?? "";
var localConfigConn = builder.Configuration.GetConnectionString("LocalPostgresConnection") ?? "";

var envSupabasePassword = Environment.GetEnvironmentVariable("SUPABASE_DB_PASSWORD");
var envSupabaseConn = Environment.GetEnvironmentVariable("SUPABASE_CONNECTION_STRING");

string resolvedConnectionString;

if (!string.IsNullOrWhiteSpace(envSupabaseConn))
{
    resolvedConnectionString = envSupabaseConn;
}
else if (!string.IsNullOrWhiteSpace(envSupabasePassword))
{
    resolvedConnectionString = supabaseConfigConn.Replace("YOUR_SUPABASE_PASSWORD", envSupabasePassword);
}
else
{
    bool supabaseOk = false;
    if (!supabaseConfigConn.Contains("YOUR_SUPABASE_PASSWORD"))
    {
        try
        {
            using var testConn = new NpgsqlConnection(supabaseConfigConn);
            testConn.Open();
            supabaseOk = true;
        }
        catch
        {
            supabaseOk = false;
        }
    }

    if (supabaseOk)
    {
        resolvedConnectionString = supabaseConfigConn;
        Console.WriteLine("[DATABASE] Conectado exitosamente a Supabase (project_ref: ntaeeplysmuqsrwwoxzn).");
    }
    else
    {
        resolvedConnectionString = localConfigConn;
        Console.WriteLine("[DATABASE] Supabase pendiente de contraseña (SUPABASE_DB_PASSWORD). Utilizando base de datos PostgreSQL local (vitisense_db) en localhost:5432.");
    }
}

// Si la base de datos local aún no existe, crearla automáticamente
if (resolvedConnectionString.Contains("localhost"))
{
    try
    {
        var builderConn = new NpgsqlConnectionStringBuilder(resolvedConnectionString) { Database = "postgres" };
        using var masterConn = new NpgsqlConnection(builderConn.ConnectionString);
        masterConn.Open();
        using var checkCmd = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = 'vitisense_db'", masterConn);
        var dbExists = checkCmd.ExecuteScalar();
        if (dbExists == null)
        {
            using var createCmd = new NpgsqlCommand("CREATE DATABASE vitisense_db", masterConn);
            createCmd.ExecuteNonQuery();
            Console.WriteLine("[DATABASE] Base de datos local 'vitisense_db' creada exitosamente.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[DATABASE] Comprobación de base de datos local: {ex.Message}");
    }
}

builder.Services.AddDbContext<VitiSenseDbContext>(options =>
{
    options.UseNpgsql(resolvedConnectionString);
});

var app = builder.Build();

// 5. Inicialización de Base de Datos y Semilla de Datos
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VitiSenseDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        logger.LogInformation("Verificando y aplicando esquema de base de datos...");
        await db.Database.EnsureCreatedAsync();

        logger.LogInformation("Sembrando datos iniciales del Valle Central de Tarija...");
        await DbInitializer.SeedAsync(db);
        logger.LogInformation("Base de datos lista con 1 Gateway, 12 Nodos, Parcelas, Insumos, Operarios y Lotes.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error durante la inicialización de la base de datos.");
    }
}

// 6. Pipeline de la Aplicación
app.UseCors("VitiSenseCorsPolicy");

// Normalizar versión OpenAPI 3.0.4 a 3.0.1 para plena compatibilidad con Swagger UI regex
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value?.EndsWith("/swagger.json", StringComparison.OrdinalIgnoreCase) == true)
    {
        var originalBodyStream = context.Response.Body;
        using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await next();

        responseBody.Seek(0, SeekOrigin.Begin);
        var text = await new StreamReader(responseBody).ReadToEndAsync();
        text = text.Replace("\"openapi\": \"3.0.4\"", "\"openapi\": \"3.0.1\"");

        context.Response.Body = originalBodyStream;
        context.Response.ContentLength = System.Text.Encoding.UTF8.GetByteCount(text);
        await context.Response.WriteAsync(text);
    }
    else
    {
        await next();
    }
});

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "VitiSense Tarija API v1");
    c.RoutePrefix = "swagger";
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthorization();

app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
