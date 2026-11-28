param([switch]$NoBrowser)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$apiDir = Join-Path $root 'backend\VitiSense.Api'
$url = 'http://localhost:5000'

function Test-VitiSense {
    try {
        $swagger = Invoke-RestMethod "$url/swagger/v1/swagger.json" -TimeoutSec 2
        return $swagger.info.title -eq 'VitiSense Tarija API'
    } catch {
        return $false
    }
}

try {
    if (Test-VitiSense) {
        Write-Host "VitiSense ya esta funcionando en $url" -ForegroundColor Green
        if (-not $NoBrowser) { Start-Process $url }
        exit 0
    }

    $listener = Get-NetTCPConnection -State Listen -LocalPort 5000 -ErrorAction SilentlyContinue
    if ($listener) {
        throw "El puerto 5000 esta ocupado por el proceso $($listener[0].OwningProcess). No se detendra automaticamente."
    }

    # La instalacion local evita depender del dotnet sin SDK del PATH del sistema.
    $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet8\dotnet.exe'
    if (-not (Test-Path $dotnet)) {
        $command = Get-Command dotnet -ErrorAction SilentlyContinue
        if (-not $command) { throw 'Instala el SDK de .NET 8 antes de iniciar.' }
        $dotnet = $command.Source
    }
    $sdks = & $dotnet --list-sdks
    if ($LASTEXITCODE -ne 0 -or -not $sdks) {
        throw "No hay un SDK disponible en $dotnet. Instala el SDK de .NET 8."
    }
    $env:DOTNET_ROOT = Split-Path $dotnet -Parent
    $env:Path = "$env:DOTNET_ROOT;$env:Path"
    $env:ASPNETCORE_ENVIRONMENT = 'Development'

    # Reiniciar solo la instancia aislada preparada para este proyecto, si se necesita.
    $localSettings = Join-Path $apiDir 'appsettings.Development.json'
    if (Test-Path $localSettings) {
        $settings = Get-Content $localSettings -Raw | ConvertFrom-Json
        $localConnection = $settings.ConnectionStrings.LocalPostgresConnection
        $usesSupabase = $env:SUPABASE_CONNECTION_STRING -or $env:SUPABASE_DB_PASSWORD
        if (-not $usesSupabase -and $localConnection -match 'Port\s*=\s*5433\s*;') {
            $dbListener = Get-NetTCPConnection -State Listen -LocalPort 5433 -ErrorAction SilentlyContinue
            if (-not $dbListener) {
                $dataDir = Join-Path $env:LOCALAPPDATA 'VitiSenseTarija\postgres-data'
                if (-not (Test-Path (Join-Path $dataDir 'PG_VERSION'))) {
                    throw 'No se encontro la base local configurada para el puerto 5433.'
                }
                $pgCtl = Get-ChildItem "$env:ProgramFiles\PostgreSQL\*\bin\pg_ctl.exe" |
                    Where-Object { Test-Path (Join-Path $_.DirectoryName 'postgres.exe') } |
                    Where-Object { (Split-Path (Split-Path $_.DirectoryName -Parent) -Leaf) -eq (Get-Content (Join-Path $dataDir 'PG_VERSION')).Trim() } |
                    Select-Object -First 1
                if (-not $pgCtl) { throw 'No se encontro pg_ctl de la version de PostgreSQL requerida.' }
                Write-Host 'Iniciando PostgreSQL local en el puerto 5433...'
                & $pgCtl.FullName -D $dataDir -l (Join-Path (Split-Path $dataDir -Parent) 'postgres.log') -o '-p 5433 -h localhost' -w start
                if ($LASTEXITCODE -ne 0) { throw 'No se pudo iniciar PostgreSQL local.' }
            }
        }
    }

    if (-not (Test-Path (Join-Path $apiDir 'public\index.html'))) {
        throw 'Falta el frontend compilado. Ejecuta npm ci y npm run build desde frontend.'
    }
    Write-Host 'Compilando VitiSense con el SDK disponible...'
    & $dotnet build (Join-Path $apiDir 'VitiSense.Api.csproj') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'La compilacion fallo; revisa el error mostrado arriba.' }

    $logDir = Join-Path $env:LOCALAPPDATA 'VitiSenseTarija\logs'
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $outputLog = Join-Path $logDir "api-$stamp.log"
    $errorLog = Join-Path $logDir "api-$stamp.error.log"
    $dll = Join-Path $apiDir 'bin\Debug\net8.0\VitiSense.Api.dll'
    $server = Start-Process -FilePath $dotnet -ArgumentList @("`"$dll`"", '--urls', $url) -WorkingDirectory $apiDir -WindowStyle Hidden -RedirectStandardOutput $outputLog -RedirectStandardError $errorLog -PassThru
    Write-Host "Esperando al servidor (PID $($server.Id))..."
    Write-Host "Registro: $outputLog"

    $deadline = (Get-Date).AddSeconds(60)
    do {
        if (Test-VitiSense) {
            Write-Host "Sistema listo: $url" -ForegroundColor Green
            Write-Host 'El servidor queda en segundo plano; no necesitas dejar esta terminal abierta.'
            if (-not $NoBrowser) { Start-Process $url }
            exit 0
        }
        $server.Refresh()
        if ($server.HasExited) {
            Get-Content $outputLog -Tail 25
            Get-Content $errorLog -Tail 25
            throw "El servidor se cerro. Revisa los registros en $logDir"
        }
        Start-Sleep -Seconds 1
    } while ((Get-Date) -lt $deadline)
    throw "El servidor no respondio en 60 segundos. Revisa $outputLog y $errorLog"
} catch {
    Write-Host "No se pudo iniciar: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
