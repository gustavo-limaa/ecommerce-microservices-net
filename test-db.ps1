param(
    [Parameter(Position = 0)]
    [ValidateSet("up", "test", "down", "run")]
    [string]$Action = "run",

    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"
$composeFiles = @("-f", "docker-compose.yml", "-f", "docker-compose.test.yml")

function Start-TestDb {
    if ([string]::IsNullOrWhiteSpace($env:MYSQL_ROOT_PASS)) {
        Write-Host "ERRO: MYSQL_ROOT_PASS chegou vazia no runner!" -ForegroundColor Red
    }
    else {
        Write-Host "OK: MYSQL_ROOT_PASS recebida (tamanho: $($env:MYSQL_ROOT_PASS.Length) caracteres)." -ForegroundColor Green
    }

    Write-Host "Subindo ambiente e gateway em http://127.0.0.1:5000 (MySQL de teste em 127.0.0.1:3308)..." -ForegroundColor Cyan
    docker compose @composeFiles up -d gateway

    Write-Host "Aguardando http://localhost:5000 responder..." -ForegroundColor Cyan
    $healthUrl = "http://127.0.0.1:5000/health/ready"

    for ($i = 0; $i -lt 45; $i++) {
   
        try {
        $resp = Invoke-WebRequest -Uri $healthUrl -TimeoutSec 2 -ErrorAction Stop
        if ($resp.StatusCode -eq 200) { return }
   }
    catch {
        Write-Host "Tentativa $($i+1): $($_.Exception.Message)" -ForegroundColor DarkGray
    }
    Start-Sleep -Seconds 2   # fora do catch, pra sempre esperar
}

    docker compose @composeFiles ps -a
    docker compose @composeFiles logs mysql gateway --tail=50
    throw "Timeout aguardando http://localhost:5000 responder."
}

function Invoke-IntegrationTests {
    $testArgs = @("test", "--configuration", "Release", "--logger", "console;verbosity=detailed")
    if (-not [string]::IsNullOrWhiteSpace($Filter)) {
        $testArgs += @("--filter", $Filter)
    }

    dotnet @testArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test falhou (exit code $LASTEXITCODE)"
    }
}

switch ($Action) {
    "up"   { Start-TestDb }
    "test" { Invoke-IntegrationTests }
    "down" { Stop-TestDb }
    "run" {
        $failed = $false
        try {
            Start-TestDb
            Invoke-IntegrationTests
        }
        catch {
            $failed = $true
            Write-Host "FALHA: $_" -ForegroundColor Red
            docker compose @composeFiles ps -a
            docker compose @composeFiles logs --tail=100   # logs ANTES do down
        }
        finally {
            Stop-TestDb
        }
        if ($failed) { exit 1 }
    }
}
function Stop-TestDb {
    Write-Host "Desativando serviços do Compose..." -ForegroundColor Yellow
    docker compose @composeFiles down
}
