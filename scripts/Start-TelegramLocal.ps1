param([switch]$Restart)
$ErrorActionPreference='Stop'
$api=(Resolve-Path (Join-Path $PSScriptRoot '..\backend\VitiSense.Api')).Path
$dll=Join-Path $api 'bin\Debug\net8.0\VitiSense.Api.dll'
if(!(Test-Path $dll)){throw 'Compila el backend antes de arrancar.'}
$dotnet=Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet8\dotnet.exe'
if(!(Test-Path $dotnet)){$dotnet='dotnet'}
$owners=@(Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique)
foreach($owner in $owners) {
    $process=Get-CimInstance Win32_Process -Filter "ProcessId=$owner"
    if(!$process -or $process.CommandLine -notlike "*$api*VitiSense.Api.dll*"){throw 'Puerto 5000 ocupado por otro proceso. No se detuvo.'}
    if(!$Restart){throw 'La API ya esta iniciada. Usa -Restart para reiniciar unicamente esta API.'}
    Stop-Process -Id $owner
}
$env:ASPNETCORE_ENVIRONMENT='Development'
Push-Location $api
try {
    # No token en argumentos. Polling real; nunca semillas, migraciones ni cambios de finca.
    & $dotnet $dll --urls http://localhost:5000 --Telegram:Mode=Polling --Telegram:Simulado=false --Database:Initialize=false --Database:ApplyMigrations=false
} finally {Pop-Location}
