param()
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\backend\VitiSense.Api\VitiSense.Api.csproj'
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet8\dotnet.exe'
if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
foreach ($scope in @('Process','User','Machine')) {
    if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable('Telegram__Token',$scope))) {
        throw "Existe Telegram__Token en el entorno $scope. Retíralo antes de guardar el token nuevo para evitar que prevalezca el anterior."
    }
    $bot = [Environment]::GetEnvironmentVariable('Telegram__BotUsername',$scope)
    if (-not [string]::IsNullOrWhiteSpace($bot) -and $bot.TrimStart('@') -ne 'NovaCore314bot') {
        throw "Telegram__BotUsername en el entorno $scope no es NovaCore314bot. Corrígelo antes de continuar."
    }
}
Write-Host 'Introduce el token SOLO en este prompt local. No lo pegues en chats.'
$secure = Read-Host 'Token del bot exclusivo de demostracion' -AsSecureString
$ptr = [IntPtr]::Zero
try {
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    $token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr).Trim()
    if ([string]::IsNullOrWhiteSpace($token)) { throw 'No se guardo nada: token vacio.' }
    # JSON por stdin: el token no aparece en argumentos de proceso ni en historial de comandos.
    $json = @{ 'Telegram:Token'=$token; 'Telegram:BotUsername'='NovaCore314bot'; 'Telegram:Mode'='Polling'; 'Telegram:Simulado'='false' } | ConvertTo-Json -Compress
    $json | & $dotnet user-secrets set --project $project
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo guardar en el almacen de secretos local.' }
    Write-Host 'Configuracion guardada para Development. Reinicia solo la API y consulta el estado.'
    Write-Host 'El bot se identifica mediante getMe; no se supone que la presencia de token sea conexion exitosa.'
} finally {
    if ($ptr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    $token = $null; $json = $null; $secure.Dispose()
}
