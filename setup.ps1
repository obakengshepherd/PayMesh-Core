#Requires -Version 7.0
<#
.SYNOPSIS
    PayMesh Core – Local Development Bootstrap
.DESCRIPTION
    Creates the directory structure, verifies prerequisites,
    builds Docker images, and starts the full PayMesh stack.
.EXAMPLE
    # Full bootstrap (first time):
    .\setup.ps1

    # Rebuild images only:
    .\setup.ps1 -Build

    # Start stack (images already built):
    .\setup.ps1 -Up

    # Tear down:
    .\setup.ps1 -Down
.NOTES
    Prerequisites: Docker Desktop, .NET 8 SDK, PowerShell 7+
#>

[CmdletBinding()]
param(
    [switch]$Build,     # Only build images
    [switch]$Up,        # Only start stack (assumes images exist)
    [switch]$Down,      # Tear down the stack
    [switch]$Logs       # Stream logs after starting
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# ── Color helpers ─────────────────────────────────────────────────────────────
function Write-Header  { Write-Host "`n═══ $args ═══" -ForegroundColor Cyan }
function Write-Step    { Write-Host "  [$args]" -ForegroundColor Yellow }
function Write-Success { Write-Host "  ✓ $args" -ForegroundColor Green }
function Write-Warn    { Write-Host "  ⚠ $args" -ForegroundColor Yellow }
function Write-Err     { Write-Host "  ✗ $args" -ForegroundColor Red }

# ── Locate repo root (where this script lives) ──────────────────────────────
$RepoRoot = $PSScriptRoot
Set-Location $RepoRoot

Write-Header "PayMesh Core – Local Setup"
Write-Host "  Repo root: $RepoRoot"

# ══════════════════════════════════════════════════════════════════════════════
# TEARDOWN
# ══════════════════════════════════════════════════════════════════════════════
if ($Down) {
    Write-Header "Tearing Down"
    docker compose down -v --remove-orphans
    Write-Success "Stack removed (volumes deleted)"
    exit 0
}

# ══════════════════════════════════════════════════════════════════════════════
# PREREQUISITE CHECK
# ══════════════════════════════════════════════════════════════════════════════
Write-Header "Checking Prerequisites"

# ── Docker
Write-Step "Docker"
try {
    $dockerVer = docker --version
    Write-Success $dockerVer
} catch {
    Write-Err "Docker is not installed or not in PATH. Install Docker Desktop."
    exit 1
}

# ── Docker Compose
Write-Step "Docker Compose"
try {
    $composeVer = docker compose version
    Write-Success $composeVer
} catch {
    Write-Err "Docker Compose plugin not found. Ensure Docker Desktop is up to date."
    exit 1
}

# ── .NET 8 SDK
Write-Step ".NET SDK"
try {
    $dotnetVer = dotnet --version
    if ($dotnetVer -notmatch "^8\.") {
        Write-Warn ".NET SDK version is $dotnetVer — expected 8.x"
    } else {
        Write-Success ".NET SDK $dotnetVer"
    }
} catch {
    Write-Err ".NET 8 SDK is not installed. Download from https://dotnet.microsoft.com"
    exit 1
}

# ── Docker daemon running?
Write-Step "Docker daemon"
try {
    docker info | Out-Null
    Write-Success "Docker daemon is running"
} catch {
    Write-Err "Docker daemon is not running. Start Docker Desktop."
    exit 1
}

# ══════════════════════════════════════════════════════════════════════════════
# DIRECTORY STRUCTURE (idempotent — creates only what's missing)
# ══════════════════════════════════════════════════════════════════════════════
Write-Header "Directory Structure"

$dirs = @(
    "services\payments\Controllers"
    "services\payments\Services"
    "services\payments\Models"
    "services\payments\Data"
    "services\settlements\Controllers"
    "services\settlements\Services"
    "services\settlements\Models"
    "services\settlements\Data"
    "services\reversals\Controllers"
    "services\reversals\Services"
    "services\reversals\Models"
    "services\reversals\Data"
    "services\reconciliation\Controllers"
    "services\reconciliation\Services"
    "services\reconciliation\Models"
    "services\reconciliation\Data"
    "services\Shared\Contracts"
    "services\Shared\Middleware"
    "services\Shared\Messaging"
    "gateway"
    "infra\postgres"
    "infra\rabbitmq"
    "infra\k8s"
)

foreach ($dir in $dirs) {
    $path = Join-Path $RepoRoot $dir
    if (-not (Test-Path $path)) {
        New-Item -ItemType Directory -Path $path -Force | Out-Null
        Write-Success "Created $dir"
    }
}
Write-Success "All directories verified"

# ══════════════════════════════════════════════════════════════════════════════
# MAKE rabbitmq_setup.sh EXECUTABLE (needed by the setup container)
# ══════════════════════════════════════════════════════════════════════════════
$setupScript = Join-Path $RepoRoot "infra\rabbitmq\rabbitmq_setup.sh"
if (Test-Path $setupScript) {
    # Git preserves the execute bit, but if cloned on Windows it might be lost
    git update-index --chmod=+x "infra/rabbitmq/rabbitmq_setup.sh" 2>/dev/null
    Write-Success "rabbitmq_setup.sh marked executable"
}

# ══════════════════════════════════════════════════════════════════════════════
# BUILD
# ══════════════════════════════════════════════════════════════════════════════
if ($Build -or (-not $Up -and -not $Down)) {
    Write-Header "Building Docker Images"
    docker compose build --parallel
    Write-Success "All images built"
}

# ══════════════════════════════════════════════════════════════════════════════
# START
# ══════════════════════════════════════════════════════════════════════════════
if (-not $Build) {
    Write-Header "Starting PayMesh Stack"
    if ($Logs) {
        docker compose up -d --build
        Write-Success "Stack started. Streaming logs (Ctrl+C to stop)…"
        docker compose logs -f --tail=50
    } else {
        docker compose up -d --build
        Write-Success "Stack started in detached mode"
    }

    # ── Wait for services to be healthy ──────────────────────────────────────
    Write-Header "Health Check"
    $maxWait = 60   # seconds
    $elapsed = 0
    $services = @(
        @{ Name="PostgreSQL";     Url="http://localhost:5432" }
        @{ Name="RabbitMQ Mgmt";  Url="http://localhost:15672" }
        @{ Name="Payments";       Url="http://localhost:8080/health" }
        @{ Name="Settlements";    Url="http://localhost:8081/health" }
        @{ Name="Reversals";      Url="http://localhost:8082/health" }
        @{ Name="Reconciliation"; Url="http://localhost:8083/health" }
        @{ Name="Kong Gateway";   Url="http://localhost:8000" }
    )

    Start-Sleep -Seconds 10   # give containers a moment
    foreach ($svc in $services) {
        $ready = $false
        $attempts = 0
        while (-not $ready -and $attempts -lt 12) {
            try {
                $resp = Invoke-WebRequest -Uri $svc.Url -TimeoutSec 3 -ErrorAction Stop
                if ($resp.StatusCode -lt 500) {
                    Write-Success "$($svc.Name) — healthy"
                    $ready = $true
                }
            } catch {
                $attempts++
                Start-Sleep -Seconds 3
            }
        }
        if (-not $ready) {
            Write-Warn "$($svc.Name) — not responding yet (check logs)"
        }
    }

    # ── Print useful URLs ────────────────────────────────────────────────────
    Write-Header "🚀 PayMesh is Running"
    Write-Host "
  ┌─────────────────────────────────────────────────────────────┐
  │  Kong Gateway (client entry)    http://localhost:8000        │
  │  Kong Admin API                 https://localhost:8444       │
  │                                                             │
  │  Payments     Swagger           http://localhost:8080/swagger│
  │  Settlements  Swagger           http://localhost:8081/swagger│
  │  Reversals    Swagger           http://localhost:8082/swagger│
  │  Reconciliation Swagger         http://localhost:8083/swagger│
  │                                                             │
  │  RabbitMQ Management UI         http://localhost:15672       │
  │  PostgreSQL (psql)              localhost:5432               │
  │  Redis CLI                      localhost:6379               │
  └─────────────────────────────────────────────────────────────┘
    " -ForegroundColor Cyan

    Write-Host "  Quick test:" -ForegroundColor Yellow
    Write-Host '  curl -X POST http://localhost:8000/api/v1/payments/authorize \' -ForegroundColor White
    Write-Host '    -H "Content-Type: application/json" \' -ForegroundColor White
    Write-Host '    -H "X-Idempotency-Key: 00000000-0000-0000-0000-000000000001" \' -ForegroundColor White
    Write-Host '    -H "Authorization: Bearer <token>' -ForegroundColor White
    Write-Host '    -d "{\"PaymentId\":\"...\",\"MerchantId\":\"MERCHANT-001\",...}"' -ForegroundColor White
    Write-Host ""
}
