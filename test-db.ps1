param(
    [Parameter(Position = 0)]
    [ValidateSet("up", "test", "down", "run")]
    [string]$Action = "run",

    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"
$composeFiles = @("-f", "docker-compose.yml", "-f", "docker-compose.test.yml")

function Test-RequiredEnv {
    $names = "MYSQL_ROOT_PASS", "MYSQL_DB_NAME", "JWT_SECRET", "JWT__Issuer",
             "JWT__Audience", "RABBITMQ_USER", "RABBITMQ_PASS"
    $missing = @()
    foreach ($name in $names) {
        $value = [Environment]::GetEnvironmentVariable($name)
        if ([string]::IsNullOrWhiteSpace($value)) {
            $missing += $name
            Write-Host "ERRO: $name vazia!" -ForegroundColor Red
        }
        else {
            Write-Host "OK: $name (tamanho: $($value.Length))" -ForegroundColor Green
        }
    }
    if ($missing.Count -gt 0) {
        throw "Variáveis vazias: $($missing -join ', ')"
    }

    $testPassword = [Environment]::GetEnvironmentVariable("MYSQL_ROOT_PASS_TEST")
    if (-not [string]::IsNullOrWhiteSpace($testPassword)) {
        $rootPassword = [Environment]::GetEnvironmentVariable("MYSQL_ROOT_PASS")
        if ($testPassword -ne $rootPassword) {
            throw "MYSQL_ROOT_PASS_TEST deve ser igual a MYSQL_ROOT_PASS."
        }
    }
}
function Show-ComposeDiagnostics {
    docker compose @composeFiles ps -a
    docker compose @composeFiles logs --tail=100
}

function Assert-ServicesAlive {

    $dead = docker compose @composeFiles ps --status exited --services
    if ($dead) {
        Show-ComposeDiagnostics
        throw "Serviços encerraram após o boot: $dead"
    }
}

function Start-TestDb {
    Test-RequiredEnv

    $rootPassword = [Environment]::GetEnvironmentVariable("MYSQL_ROOT_PASS")
    [Environment]::SetEnvironmentVariable(
        "ConnectionStrings__AuthConnection",
        "Server=127.0.0.1;Port=3308;Database=ecommerce_auth_testes_db;Uid=root;Pwd=$rootPassword;",
        "Process")
    [Environment]::SetEnvironmentVariable(
        "ConnectionStrings__CatalogoConnection",
        "Server=127.0.0.1;Port=3308;Database=ecommerce_catalogo_testes_db;Uid=root;Pwd=$rootPassword;",
        "Process")
    [Environment]::SetEnvironmentVariable(
        "ConnectionStrings__PedidoConnection",
        "Server=127.0.0.1;Port=3308;Database=ecommerce_pedido_testes_db;Uid=root;Pwd=$rootPassword;",
        "Process")

    Write-Host "Subindo ambiente e gateway em http://127.0.0.1:5000 (MySQL de teste em 127.0.0.1:3308)..." -ForegroundColor Cyan
    docker compose @composeFiles up -d --wait --wait-timeout 180 gateway


    $code = $LASTEXITCODE
    if ($code -ne 0) {
    Show-ComposeDiagnostics
    throw "docker compose up falhou ou estourou o tempo (exit code $code)"
}

    # Janela para pegar serviço que cai logo depois do boot
    Start-Sleep -Seconds 10
    Assert-ServicesAlive

    Write-Host "Aguardando http://127.0.0.1:5000 responder..." -ForegroundColor Cyan
    $healthUrl = "http://127.0.0.1:5000/health/ready"

    for ($i = 0; $i -lt 45; $i++) {
        try {
            $resp = Invoke-WebRequest -Uri $healthUrl -TimeoutSec 2 -ErrorAction Stop
            if ($resp.StatusCode -eq 200) {
                Write-Host "Gateway pronto (HTTP 200)." -ForegroundColor Green
                Assert-ServicesAlive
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


switch ($Action) {
    "up"   { Start-TestDb }
    "test" { Invoke-IntegrationTests }
    "down" { Stop-TestDb }
    "run" {
        $failed = $false
        $inTests = $false
        try {
            Start-TestDb          # já mostra diagnóstico quando falha
            $inTests = $true
            Invoke-IntegrationTests
        }
        catch {
            $failed = $true
            Write-Host "FALHA: $_" -ForegroundColor Red
            # Se a falha foi nos testes, os logs ainda não foram mostrados.
            # Precisa vir ANTES do down, senão a evidência some.
            if ($inTests) { Show-ComposeDiagnostics }
        }
        finally {
            Stop-TestDb
        }
        if ($failed) { exit 1 }
    }
}