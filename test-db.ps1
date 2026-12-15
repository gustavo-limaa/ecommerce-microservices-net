param(
    [Parameter(Position = 0)]
    [ValidateSet("up", "test", "down", "run")]
    [string]$Action = "run",

    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"
$composeFiles = @("-f", "docker-compose.yml", "-f", "docker-compose.test.yml")

# ---------------------------------------------------------------
# FUNÇÕES (sempre declaradas ANTES do switch no fim do arquivo)
# ---------------------------------------------------------------

function Test-RequiredEnv {
    foreach ($name in "MYSQL_ROOT_PASSWORD", "MYSQL_ROOT_PASS", "MYSQL_ROOT_PASS_TEST") {
        $value = [Environment]::GetEnvironmentVariable($name)
        if ([string]::IsNullOrWhiteSpace($value)) {
            Write-Host "ERRO: $name chegou vazia no runner!" -ForegroundColor Red
        }
        else {
            Write-Host "OK: $name recebida (tamanho: $($value.Length) caracteres)." -ForegroundColor Green
        }
    }
}

function Show-ComposeDiagnostics {
    docker compose @composeFiles ps -a
    docker compose @composeFiles logs --tail=100
}

function Start-TestDb {
    Test-RequiredEnv
    $cfg = docker compose @composeFiles config --format json | ConvertFrom-Json 
    Write-Host "Variáveis que o serviço mysql vai receber:" -ForegroundColor Cyan
    $cfg.services.mysql.environment.PSObject.Properties | ForEach-Object {
    Write-Host ("  {0} (tamanho: {1})" -f $_.Name, ("$($_.Value)").Length)
    }
    Write-Host "Subindo ambiente e gateway em http://127.0.0.1:5000 (MySQL de teste em 127.0.0.1:3308)..." -ForegroundColor Cyan
    docker compose @composeFiles up -d gateway

    # Comando nativo não lança exceção sozinho: precisa checar o exit code
    if ($LASTEXITCODE -ne 0) {
        Show-ComposeDiagnostics
        throw "docker compose up falhou (exit code $LASTEXITCODE)"
    }

    Write-Host "Aguardando http://127.0.0.1:5000 responder..." -ForegroundColor Cyan
    $healthUrl = "http://127.0.0.1:5000/health/ready"

    for ($i = 0; $i -lt 45; $i++) {
        try {
            $resp = Invoke-WebRequest -Uri $healthUrl -TimeoutSec 2 -ErrorAction Stop
            if ($resp.StatusCode -eq 200) {
                Write-Host "Gateway pronto (HTTP 200)." -ForegroundColor Green
                return
            }
        }
        catch {
            Write-Host "Tentativa $($i + 1)/45: $($_.Exception.Message)" -ForegroundColor DarkGray
        }
        Start-Sleep -Seconds 2
    }

    Show-ComposeDiagnostics
    throw "Timeout aguardando $healthUrl responder."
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

function Stop-TestDb {
    Write-Host "Desativando serviços do Compose..." -ForegroundColor Yellow
    docker compose @composeFiles down
}

# ---------------------------------------------------------------
# EXECUÇÃO (sempre por último)
# ---------------------------------------------------------------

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
            # Logs ANTES do down, senão a evidência some
            Show-ComposeDiagnostics
        }
        finally {
            Stop-TestDb
        }
        if ($failed) { exit 1 }
    }
}