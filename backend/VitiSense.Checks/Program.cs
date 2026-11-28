using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitiSense.Api.Data;

// Pruebas de integracion sin dependencias externas: datos y esquema propios, eliminados al terminar.
var apiDir = Environment.GetEnvironmentVariable("VITISENSE_API_DIR")
    ?? Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "backend/VitiSense.Api"));
var settingsFile = Path.Combine(apiDir, "appsettings.Development.json");
var connection = Environment.GetEnvironmentVariable("VITISENSE_CHECK_CONNECTION");
if (string.IsNullOrWhiteSpace(connection))
{
    using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(settingsFile));
    connection = settings.RootElement.GetProperty("ConnectionStrings").GetProperty("LocalPostgresConnection").GetString();
}
var schema = "vitisense_check_" + Guid.NewGuid().ToString("N");
var sandbox = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema, Pooling = false }.ConnectionString;
var options = new DbContextOptionsBuilder<VitiSenseDbContext>().UseNpgsql(sandbox).Options;
await using var db = new VitiSenseDbContext(options, new CampoScope());
var logs = new ConcurrentQueue<string>();
Process? server = null;
var checks = 0;
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
listener.Stop();
using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}"), Timeout = TimeSpan.FromSeconds(20) };

void Assert(bool valid, string message)
{
    if (!valid) throw new Exception(message);
    checks++;
    Console.WriteLine($"OK {checks}: {message}");
}

async Task StartServer()
{
    var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? Environment.ProcessPath!)
    {
        WorkingDirectory = apiDir,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };
    start.ArgumentList.Add(typeof(VitiSenseDbContext).Assembly.Location);
    start.ArgumentList.Add("--urls");
    start.ArgumentList.Add(http.BaseAddress!.ToString());
    start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
    start.Environment["ConnectionStrings__LocalPostgresConnection"] = sandbox;
    start.Environment["ConnectionStrings__SupabaseConnection"] = "YOUR_SUPABASE_PASSWORD";
    start.Environment.Remove("SUPABASE_CONNECTION_STRING");
    start.Environment.Remove("SUPABASE_DB_PASSWORD");
    server = new Process { StartInfo = start };
    server.OutputDataReceived += (_, e) => { if (e.Data != null) logs.Enqueue(e.Data); };
    server.ErrorDataReceived += (_, e) => { if (e.Data != null) logs.Enqueue(e.Data); };
    server.Start();
    server.BeginOutputReadLine();
    server.BeginErrorReadLine();
    for (var i = 0; i < 120; i++)
    {
        if (server.HasExited) throw new Exception("El servidor de pruebas se cerro. " + string.Join('\n', logs.TakeLast(20)));
        try
        {
            using var ready = await http.GetAsync("/swagger/v1/swagger.json");
            if (ready.IsSuccessStatusCode) return;
        }
        catch (HttpRequestException) { }
        await Task.Delay(500);
    }
    throw new Exception("Timeout al iniciar el servidor de pruebas.");
}

async Task StopServer()
{
    if (server is { HasExited: false }) { server.Kill(true); await server.WaitForExitAsync(); }
    server?.Dispose();
    server = null;
}

async Task<JsonNode> Call(string method, string path, string? token = null, object? body = null, int expected = 200)
{
    using var request = new HttpRequestMessage(new HttpMethod(method), path);
    if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    if (body != null) request.Content = JsonContent.Create(body);
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    Assert((int)response.StatusCode == expected, $"{method} {path}: HTTP {expected}" + ((int)response.StatusCode == expected ? "" : $" (real {(int)response.StatusCode}: {text})"));
    return string.IsNullOrEmpty(text) ? new JsonObject() : JsonNode.Parse(text)!;
}

async Task<string> Login(string email, string password = "Tarija2026!") =>
    (await Call("POST", "/api/auth/login", body: new { email, password }))["token"]!.GetValue<string>();
static int Id(JsonNode node) => node["id"]!.GetValue<int>();
static int Count(JsonNode node) => node.AsArray().Count;

try
{
    // Identificador generado exclusivamente con GUID, nunca con entrada del usuario.
    var createSchema = $"CREATE SCHEMA \"{schema}\"";
    await db.Database.ExecuteSqlRawAsync(createSchema);
    await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
    // Simular el esquema anterior para verificar tambien la migracion no destructiva.
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "Operarios" DROP COLUMN "UsuarioId" CASCADE;
        ALTER TABLE "Operarios" DROP COLUMN "ParcelaId" CASCADE;
        ALTER TABLE "Operarios" DROP COLUMN "FincaId" CASCADE;
        """);
    await StartServer();
    var admin = await Login("bodega@vitisense.bo");
    foreach (var endpoint in new[] { "/api/nodos?fincaId=1", "/api/gateways", "/api/dashboard/kpis-gerenciales?fincaId=1", "/api/insumos", "/api/lotes?fincaId=1", "/api/gateway/log-paquetes?limite=40&fincaId=1", "/api/dashboard/alertas-recientes?soloActivas=true&fincaId=1", "/api/ia/benchmark?fincaId=1", "/api/soporte/tickets" })
        await Call("GET", endpoint, admin);
    var parcelas = (await Call("GET", "/api/parcelas?fincaId=1", admin)).AsArray();
    var primera = parcelas[0]!.DeepClone();
    var primeraId = Id(primera);
    var otraParcelaId = Id(parcelas[1]!);
    var superficie = primera["hectareas"]!.GetValue<double>();
    primera["hectareas"] = superficie - 0.5;
    await Call("PUT", $"/api/parcelas/{primeraId}", admin, primera);
    var parcelaBody = new { fincaId = 1, nombre = "Cuartel de integracion", variedadUva = "Malbec", hectareas = 0.5, umbralHumedadMinPct = 37 };
    var nuevaParcela = await Call("POST", "/api/parcelas", admin, parcelaBody, 201);
    var parcelaId = Id(nuevaParcela);
    await Call("POST", "/api/parcelas", admin, parcelaBody, 409);
    await Call("POST", "/api/parcelas", admin, new { fincaId = 1, nombre = "Superficie excedida", variedadUva = "Syrah", hectareas = 0.1, umbralHumedadMinPct = 35 }, 400);
    await Call("POST", "/api/parcelas", admin, new { fincaId = 1, nombre = " ", variedadUva = "Syrah", hectareas = -1, umbralHumedadMinPct = 0 }, 400);

    var workerBody = new { nombre = "Operario Integracion A", ci = "CHECK-A", cargo = "Regador", fincaId = 1, parcelaId, crearCuenta = true, email = "check-a@example.test", password = "Integracion2026!" };
    var worker = await Call("POST", "/api/operarios", admin, workerBody, 201);
    var workerId = Id(worker);
    Assert(!worker.ToJsonString().Contains("password", StringComparison.OrdinalIgnoreCase), "No se exponen contrasenas ni hashes");
    await Call("POST", "/api/operarios", admin, workerBody, 409);
    await Call("POST", "/api/operarios", admin, new { nombre = "Duplicado email", ci = "CHECK-EMAIL", cargo = "Regador", fincaId = 1, crearCuenta = true, email = workerBody.email, password = workerBody.password }, 409);
    await Call("POST", "/api/operarios", admin, new { nombre = "Asignacion invalida", ci = "CHECK-BAD", cargo = "Regador", fincaId = 2, parcelaId, crearCuenta = true, email = "bad@example.test", password = workerBody.password }, 400);
    await Call("POST", "/api/auth/login", body: new { email = "bad@example.test", password = workerBody.password }, expected: 401);
    await Call("POST", "/api/operarios", admin, new { nombre = "Password corto", ci = "CHECK-SHORT", cargo = "Regador", fincaId = 1, crearCuenta = true, email = "short@example.test", password = "abc" }, 400);
    var workerB = await Call("POST", "/api/operarios", admin, new { nombre = "Operario B", ci = "CHECK-B", cargo = "Podador", fincaId = 1, parcelaId = otraParcelaId, crearCuenta = true, email = "check-b@example.test", password = workerBody.password }, 201);
    var workerC = await Call("POST", "/api/operarios", admin, new { nombre = "Operario C", ci = "CHECK-C", cargo = "Regador", fincaId = 2, crearCuenta = true, email = "check-c@example.test", password = workerBody.password }, 201);
    var sinCuenta = await Call("POST", "/api/operarios", admin, new { nombre = "Operario sin cuenta", ci = "CHECK-D", cargo = "Regador", fincaId = 1 }, 201);
    await Call("PUT", $"/api/operarios/{Id(sinCuenta)}", admin, new { nombre = "Operario con cuenta", ci = "CHECK-D", cargo = "Regador", fincaId = 1, crearCuenta = true, email = "check-d@example.test", password = workerBody.password });
    await Login("check-d@example.test", workerBody.password);
    await Call("PUT", $"/api/operarios/{Id(workerB)}", admin, new { nombre = "CI duplicado", ci = "CHECK-A", cargo = "Regador", fincaId = 1 }, 409);

    var order = await Call("POST", "/api/ordenes", admin, new { parcelaId, operarioAsignadoId = workerId, tipoLabor = "Poda", descripcionTarea = "Orden A", horasEstimadas = 1 }, 201);
    var orderB = await Call("POST", "/api/ordenes", admin, new { parcelaId = otraParcelaId, operarioAsignadoId = Id(workerB), tipoLabor = "Poda", descripcionTarea = "Orden B", horasEstimadas = 1 }, 201);
    await Call("POST", "/api/ordenes", admin, new { parcelaId = primeraId, operarioAsignadoId = workerId, descripcionTarea = "Asignacion incorrecta" }, 400);
    var token = await Login(workerBody.email, workerBody.password);
    Assert(Count(await Call("GET", "/api/fincas", token)) == 1, "Operario solo ve su finca");
    Assert(Count(await Call("GET", "/api/parcelas", token)) == 1, "Operario solo ve su parcela");
    Assert(Count(await Call("GET", "/api/parcelas?fincaId=2", token)) == 0, "No puede consultar parcelas de otra finca");
    Assert(Count(await Call("GET", "/api/operarios", token)) == 1, "No se exponen los CI de otros trabajadores");
    var ownOrders = await Call("GET", "/api/ordenes", token);
    Assert(Count(ownOrders) == 1 && Id(ownOrders[0]!) == Id(order), "Operario solo ve su orden asignada");
    await Call("POST", "/api/operarios", token, workerBody, 403);
    await Call("POST", "/api/parcelas", token, parcelaBody, 403);
    await Call("GET", "/api/ia/analisis-actual", token, expected: 403);
    await Call("POST", $"/api/ordenes/{Id(orderB)}/completar", token, new { }, 404);
    await Call("POST", "/api/labores", token, new { parcelaId = otraParcelaId, operarioId = workerId, tipoLabor = "Poda", horas = 1 }, 404);
    await Call("POST", "/api/labores", token, new { parcelaId, operarioId = Id(workerB), tipoLabor = "Poda", horas = 1 }, 404);
    await Call("POST", $"/api/ordenes/{Id(order)}/completar", token, new { horasReales = 1 });
    var labores = await Call("GET", "/api/labores", token);
    Assert(Count(labores) == 1 && labores[0]!["operarioId"]!.GetValue<int>() == workerId, "Solo se devuelve la bitacora propia");
    Assert(labores[0]!["costoTotalBob"]!.GetValue<decimal>() == 0, "Costos ocultos al operario");
    var tokenB = await Login("check-b@example.test", workerBody.password);
    Assert(Id((await Call("GET", "/api/parcelas", tokenB))[0]!) == otraParcelaId, "El alcance cambia correctamente entre usuarios");
    var tokenC = await Login("check-c@example.test", workerBody.password);
    Assert(Id((await Call("GET", "/api/fincas", tokenC))[0]!) == 2, "Otra cuenta accede solo a su finca diferente");
    Assert(Count(await Call("GET", "/api/fincas", admin)) == 3, "El administrador conserva acceso a todas las fincas");
    var sinSensores = (await Call("GET", "/api/ia/analisis-actual?fincaId=1", admin))["predicciones"]!.AsArray();
    Assert(!sinSensores.Any(p => p!["parcelaId"]!.GetValue<int>() == parcelaId), "La parcela sin telemetria no genera predicciones ficticias");

    // Persistencia y aplicacion idempotente del esquema: reiniciar el mismo servidor/datos.
    await StopServer();
    await StartServer();
    token = await Login(workerBody.email, workerBody.password);
    Assert(Count(await Call("GET", "/api/parcelas?fincaId=1", admin)) == parcelas.Count + 1, "La nueva parcela sobrevive al reinicio");
    Assert((await Call("GET", "/api/ordenes", token))[0]!["estado"]!.GetValue<string>() == "Completada", "La orden completada no se reinicializa con la demo");
    var cuenta = (await Call("GET", "/api/operarios", token))[0]!;
    Assert(cuenta["parcelaId"]!.GetValue<int>() == parcelaId && cuenta["tieneCuenta"]!.GetValue<bool>(), "Cuenta y asignaciones sobreviven al reinicio");
    await Call("PUT", $"/api/operarios/{workerId}", admin, new { nombre = workerBody.nombre, ci = workerBody.ci, cargo = workerBody.cargo, fincaId = 1, parcelaId = primeraId, crearCuenta = true, email = workerBody.email });
    Assert(Id((await Call("GET", "/api/parcelas", token))[0]!) == primeraId, "Reasignacion aplica incluso a un JWT ya emitido");
    await Login(workerBody.email, workerBody.password);

    // Comprobacion visual opcional sobre este mismo esquema aislado, nunca sobre datos reales.
    var browserScript = Environment.GetEnvironmentVariable("VITISENSE_BROWSER_CHECK");
    if (!string.IsNullOrWhiteSpace(browserScript))
    {
        var browserStart = new ProcessStartInfo("node") { UseShellExecute = false };
        browserStart.ArgumentList.Add(browserScript);
        browserStart.Environment["VITISENSE_TEST_URL"] = http.BaseAddress!.ToString();
        using var browser = Process.Start(browserStart)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await browser.WaitForExitAsync(timeout.Token); }
        catch { if (!browser.HasExited) browser.Kill(true); throw; }
        Assert(browser.ExitCode == 0, "Flujos de navegador en el esquema aislado");
    }
    Console.WriteLine($"\n{checks} comprobaciones correctas. Esquema aislado: {schema}.");
}
catch
{
    Console.Error.WriteLine(string.Join('\n', logs.TakeLast(30)));
    throw;
}
finally
{
    await StopServer();
    var dropSchema = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
    await db.Database.ExecuteSqlRawAsync(dropSchema);
}
