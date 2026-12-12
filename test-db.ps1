param(
    [Parameter(Position = 0)]
    [ValidateSet("up", "test", "down", "run")]
    [string]$Action = "run",

    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"
$composeFiles = @("-f", "docker-compose.yml", "-f", "docker-compose.test.yml")
if ([string]::IsNullOrWhiteSpace($env:MYSQL_ROOT_PASS))
 { Write-Host "AVISO: MYSQL_ROOT_PASS esta vazia no ambiente do runner!" -ForegroundColor Red }
function Start-TestDb {
    Write-Host "Subindo mysql de teste em 127.0.0.1:3308..." -ForegroundColor Cyan
    docker compose @composeFiles up -d mysql

    Write-Host "Aguardando mysql ficar healthy..." -ForegroundColor Cyan
    for ($i = 0; $i -lt 30; $i++) {
        $containerId = docker compose @composeFiles ps -q mysql
        if ($containerId) {
            $health = docker inspect --format "{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}" $containerId
            if ($health -eq "healthy" -or $health -eq "running") {
                Write-Host "MySQL pronto ($health)." -ForegroundColor Green
                return
            }
        }
        Start-Sleep -Seconds 2
    }
  docker compose @composeFiles ps -a
  docker compose @composeFiles logs mysql --tail=50
    throw "Timeout aguardando o serviço mysql ficar pronto."
}

function Invoke-IntegrationTests {
    Write-Host "Executando dotnet test..." -ForegroundColor Cyan
    if ([string]::IsNullOrWhiteSpace($Filter)) {
        dotnet test
    }
    else {
        dotnet test --filter $Filter
    }
}

function Stop-TestDb {
    Write-Host "Desativando apenas o serviço mysql (sem derrubar o restante)..." -ForegroundColor Yellow
    docker compose @composeFiles stop mysql
}

switch ($Action) {
    "up" {
        Start-TestDb
    }
    "test" {
        Invoke-IntegrationTests
    }
    "down" {
        Stop-TestDb
    }
    "run" {
        try {
            Start-TestDb
            Invoke-IntegrationTests
        }
        finally {
            Stop-TestDb
        }
    }
}