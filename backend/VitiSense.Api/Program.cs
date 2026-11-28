using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Npgsql;
using System.Text;
using System.Text.Json.Serialization;
using VitiSense.Api.Data;
using VitiSense.Api.Services;
using VitiSense.Api.Campo;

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

// 3. Autenticación JWT y Autorización RBAC
var jwtKey = builder.Configuration["Jwt:Key"] ?? "VitiSenseTarijaTacticalAgroSecretKey2026SecureJWTKeyValleCentralTolomosaUriondo!";
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "VitiSenseTarija";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "VitiSenseApp";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(5)
    };
});

builder.Services.AddAuthorization();
builder.Services.AddScoped<CampoScope>();

// 4. Swagger / OpenAPI con Metadatos Agrotech y Soporte Bearer JWT
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.MapType<IFormFile>(() => new OpenApiSchema { Type = "string", Format = "binary" });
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

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Ingrese el token JWT obtenido en /api/auth/login. Ejemplo: 'Bearer eyJhbGciOi...'"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// 5. Configuración Resiliente de Base de Datos (Supabase con Fallback a PostgreSQL Local)
var supabaseConfigConn = builder.Configuration.GetConnectionString("SupabaseConnection") ?? "";
var localConfigConn = builder.Configuration.GetConnectionString("LocalPostgresConnection") ?? "";

var envSupabasePassword = Environment.GetEnvironmentVariable("SUPABASE_DB_PASSWORD");
var envSupabaseConn = Environment.GetEnvironmentVariable("SUPABASE_CONNECTION_STRING");
// Render / Heroku exponen DATABASE_URL en formato URI (postgres://user:pass@host:port/db)
if (string.IsNullOrWhiteSpace(envSupabaseConn))
{
    envSupabaseConn = Environment.GetEnvironmentVariable("DATABASE_URL");
}
if (!string.IsNullOrWhiteSpace(envSupabaseConn) &&
    (envSupabaseConn.StartsWith("postgres://") || envSupabaseConn.StartsWith("postgresql://")))
{
    var uri = new Uri(envSupabaseConn);
    var credenciales = uri.UserInfo.Split(':', 2);
    var uriBuilder = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.Port > 0 ? uri.Port : 5432,
        Database = uri.AbsolutePath.TrimStart('/'),
        Username = Uri.UnescapeDataString(credenciales[0]),
        Password = credenciales.Length > 1 ? Uri.UnescapeDataString(credenciales[1]) : "",
        SslMode = uri.Host.Contains('.') ? SslMode.Require : SslMode.Prefer
    };
    // El Session pooler de Supabase (puerto 5432) admite como maximo 15 clientes por proyecto.
    // Limitar el pool de Npgsql evita EMAXCONNSESSION en rafagas de peticiones paralelas del frontend:
    // las peticiones esperan una conexion libre en lugar de fallar.
    if (uri.Host.EndsWith("pooler.supabase.com", StringComparison.OrdinalIgnoreCase))
    {
        uriBuilder.MaxPoolSize = int.TryParse(Environment.GetEnvironmentVariable("DB_MAX_POOL_SIZE"), out var maxPool) && maxPool > 0
            ? maxPool
            : 10;
    }
    envSupabaseConn = uriBuilder.ConnectionString;
}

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
if (builder.Configuration.GetValue("Database:Initialize", false) && resolvedConnectionString.Contains("localhost"))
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
    var historySchema = new NpgsqlConnectionStringBuilder(resolvedConnectionString).SearchPath ?? "public";
    options.UseNpgsql(resolvedConnectionString, pg => pg.MigrationsHistoryTable("__EFMigrationsHistory", historySchema));
});

builder.Services.AddScoped<IaAgronomicaService>();
var telegramSection = builder.Configuration.GetSection("Telegram");
builder.Services.Configure<TelegramOptions>(telegramSection);
builder.Services.Configure<DispositivosOptions>(builder.Configuration.GetSection("Dispositivos"));
builder.Services.Configure<ModoDemoOptions>(builder.Configuration.GetSection("ModoDemo"));
// Telegram:Simulado=true solo en pruebas: nunca abre conexiones con Telegram ni envia a personas reales.
if (telegramSection.GetValue<bool>("Simulado"))
    builder.Services.AddSingleton<ITelegramTransport, TelegramSimuladoTransport>();
else
    builder.Services.AddSingleton<ITelegramTransport, TelegramService>();
builder.Services.AddScoped<CampoAccess>();
builder.Services.AddScoped<VitiSense.Api.SantaAna.SantaAnaService>();
builder.Services.AddScoped<LinkService>();
builder.Services.AddScoped<TrabajoService>();
builder.Services.AddScoped<BitacoraService>();
builder.Services.AddScoped<TelegramUpdateHandler>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddHostedService<TelegramWorker>();
builder.Services.AddSingleton<TelegramRuntime>();

var app = builder.Build();

// Migracion explicita, sin semillas ni cambios de finca. Desactivada por defecto.
if (builder.Configuration.GetValue("Database:ApplyMigrations", false))
{
    using var migrationScope = app.Services.CreateScope();
    await migrationScope.ServiceProvider.GetRequiredService<VitiSenseDbContext>().Database.MigrateAsync();
    if (builder.Configuration.GetValue("Database:MigrateOnly", false)) return;
}

// 6. Inicialización de Base de Datos y Semilla de Datos
if (builder.Configuration.GetValue("Database:Initialize", false))
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VitiSenseDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        logger.LogInformation("Verificando y aplicando esquema de base de datos...");
        await db.Database.EnsureCreatedAsync();

        // Supabase ya trae tablas propias (auth, storage), por lo que EnsureCreated asume
        // que la base existe y no crea el esquema VitiSense. Se crean las tablas del modelo
        // explicitamente si el esquema public aun no contiene la tabla central "Parcelas".
        var conexion = db.Database.GetDbConnection();
        if (conexion.State != System.Data.ConnectionState.Open) await conexion.OpenAsync();
        await using (var cmdExiste = conexion.CreateCommand())
        {
            cmdExiste.CommandText = "SELECT to_regclass('\"Parcelas\"') IS NOT NULL";
            var existe = (bool)(await cmdExiste.ExecuteScalarAsync() ?? false);
            if (!existe)
            {
                logger.LogInformation("Esquema VitiSense ausente en public: creando tablas del modelo...");
                await db.Database.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            }
        }

        // Migraciones aditivas e idempotentes: siempre despues de que existan las tablas del modelo
        await CampoSchema.ApplyAsync(db);
        await TelemetriaSchema.ApplyAsync(db);
        // EnsureCreated no crea la tabla de historial. En bases creadas por EnsureCreated
        // (o en esquemas aislados de pruebas) se crea antes de migrar para que MigrateAsync
        // no falle con "relation __EFMigrationsHistory does not exist".
        // EnsureCreated solo inicializa una BD nueva. Los cambios incrementales se
        // registran en __EFMigrationsHistory sin recrear ni vaciar tablas existentes.
        await db.Database.MigrateAsync();
        logger.LogInformation("Sembrando datos iniciales del Valle Central de Tarija...");
        await DbInitializer.SeedAsync(db);
        logger.LogInformation("Base de datos lista con Usuarios RBAC, Gateway, Nodos, Parcelas, Insumos, Operarios y Lotes.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error durante la inicialización de la base de datos.");
    }
}

// 7. Pipeline de la Aplicación
app.UseCors("VitiSenseCorsPolicy");

// Manejo estructurado de errores JSON en endpoints /api para nunca romper respuestas HTTP ni CORS
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        if (context.Request.Path.StartsWithSegments("/api") && !context.Response.HasStarted)
        {
            context.Response.StatusCode = ex is CampoException ce ? ce.Status : StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new
            {
                mensaje = ex is CampoException error ? error.Message : "No se pudo guardar. Reintenta con la misma confirmacion o consulta al encargado."
            });
            return;
        }
        throw;
    }
});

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

app.UseAuthentication();
app.UseAuthorization();

// Las cuentas individuales de campo solo ven su asignacion vigente y sus ordenes.
app.Use(async (context, next) =>
{
    if (context.User.IsInRole(VitiSense.Api.Models.RolesUsuario.OperarioCampo))
    {
        var campo = context.RequestServices.GetRequiredService<CampoScope>();
        campo.Restringido = true; // Fallar cerrado tambien para cuentas sin asignacion.
        var db = context.RequestServices.GetRequiredService<VitiSenseDbContext>();
        var id = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(id, out var usuarioId))
        {
            context.Response.StatusCode = 401;
            return;
        }
        var operario = await db.Operarios.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(o => o.UsuarioId == usuarioId && o.Activo && o.Usuario != null && o.Usuario.Activo);
        if (operario?.FincaId == null)
        {
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { mensaje = "La cuenta no tiene una finca asignada. Contacta al administrador." });
            return;
        }
        campo.OperarioId = operario.Id;
        campo.FincaId = operario.FincaId;
        campo.ParcelaId = operario.ParcelaId;
        campo.ParcelaIds = await db.OperarioParcelas.Where(x => x.OperarioId == operario.Id).Select(x => x.ParcelaId).ToArrayAsync();
    }
    await next();
});

app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
