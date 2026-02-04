# PayMesh Core
> **Distributed Payment Processing Platform — built for South African financial infrastructure.**

A production-grade microservices payment orchestration system implementing authorization, settlement, reversal, and reconciliation workflows. Designed around the reliability, compliance, and latency requirements of SA banking rails (BankservAfrica / NAPS).

---

## Table of Contents
1. [Architecture Overview](#1-architecture-overview)
2. [Tech Stack](#2-tech-stack)
3. [Repository Layout](#3-repository-layout)
4. [Quick Start (Docker)](#4-quick-start-docker)
5. [Kubernetes Deployment](#5-kubernetes-deployment)
6. [Service Contracts & API Reference](#6-service-contracts--api-reference)
7. [Key Design Decisions](#7-key-design-decisions)
8. [Data Flow: End-to-End Payment Lifecycle](#8-data-flow-end-to-end-payment-lifecycle)
9. [Security Model](#9-security-model)
10. [Observability](#10-observability)
11. [Scaling & Resilience](#11-scaling--resilience)
12. [Production Checklist](#12-production-checklist)

---

## 1. Architecture Overview

```
                              ┌─────────────────────────────────────────────────┐
                              │                  KONG GATEWAY                    │
   Client / Mobile App        │  ┌─────────┐  Rate Limiting   CORS   Corr-ID   │
        │                     │  │  :8000  │  Request Size    JWT    Logging    │
        │  HTTPS              │  └────┬────┘                                   │
        └────────────────────►│       │                                        │
                              │       ├──────────────┬──────────────┬────────── │
                              └───────┼──────────────┼──────────────┼─────────┘
                                      │              │              │
                    ┌─────────────────▼──┐  ┌────────▼───────┐  ┌──▼─────────────┐
                    │   PAYMENTS :8080   │  │ SETTLEMENTS    │  │  REVERSALS     │
                    │  ┌───────────────┐ │  │   :8081        │  │    :8082       │
                    │  │ Authorization │ │  │ ┌────────────┐ │  │ ┌────────────┐ │
                    │  │   Engine      │ │  │ │ Batch      │ │  │ │ Full /     │ │
                    │  │ Idempotency   │ │  │ │ Settlement │ │  │ │ Partial    │ │
                    │  │ Acquirer Call  │ │  │ │ Fee Calc   │ │  │ │ Refund     │ │
                    │  └───────┬───────┘ │  │ └─────┬──────┘ │  │ └─────┬──────┘ │
                    └──────────┼─────────┘  └───────┼────────┘  └───────┼────────┘
                               │                    │                   │
                               │    ┌───────────────┼───────────────────┘
                               ▼    ▼               ▼
                         ┌─────────────────────────────┐
                         │      RabbitMQ  :5672         │
                         │  Exchange: paymesh.events    │
                         │  (topic)                     │
                         │                              │
                         │  Queues:                     │
                         │   • paymesh.payments         │
                         │   • paymesh.settlements      │
                         │   • paymesh.reversals        │
                         │   • paymesh.reconciliation   │
                         │   • paymesh.dlq  (DLQ)       │
                         └──────────────┬──────────────┘
                                        │
                                        ▼
                              ┌──────────────────┐
                              │  RECONCILIATION  │
                              │     :8083        │
                              │ ┌──────────────┐ │
                              │ │ Matching     │ │
                              │ │ Engine       │ │
                              │ │ Discrepancy  │ │
                              │ │ Detection    │ │
                              │ └──────────────┘ │
                              └──────────────────┘

  ┌─────────────────────────────────────────────────────────────────┐
  │                     DATA LAYER                                   │
  │                                                                 │
  │  ┌───────────┐  ┌───────────────┐  ┌───────────┐  ┌──────────┐ │
  │  │ PG :5432  │  │  Redis :6379  │  │ RabbitMQ  │  │  Kong    │ │
  │  │           │  │  Idempotency  │  │  Broker   │  │  Admin   │ │
  │  │ 4 DBs     │  │  Cache        │  │           │  │  :8444   │ │
  │  │ (1 per    │  │  (24h TTL)    │  │  DLX/DLQ  │  │          │ │
  │  │  service) │  │               │  │           │  │          │ │
  │  └───────────┘  └───────────────┘  └───────────┘  └──────────┘ │
  └─────────────────────────────────────────────────────────────────┘
```

---

## 2. Tech Stack

| Layer | Technology | Why |
|-------|-----------|-----|
| Backend | .NET 8 (C#) | First-class async, EF Core ORM, production-proven in fintech |
| Database | PostgreSQL 16 | ACID, JSON columns, native UUID type, strong SA ecosystem |
| Cache / Idempotency | Redis 7 | Sub-ms latency, TTL-native, distributed lock capable |
| Messaging | RabbitMQ 3 | Durable queues, topic routing, DLX pattern, SA-region available |
| Gateway | Kong (db-less) | Lua-extensible, rate limiting, CORS, correlation IDs out of the box |
| Containers | Docker + Compose | Local dev parity with production |
| Orchestration | Kubernetes | HPA, rolling deploys, health probes, secret management |
| Logging | Serilog | Structured JSON logs, enrichment context, sink-agnostic |
| API Docs | Swagger / OpenAPI 3 | Auto-generated from C# XML docs + annotations |

---

## 3. Repository Layout

```
PayMesh-Core/
├── docker-compose.yml          ← Single command: full stack up
├── setup.ps1                   ← PowerShell bootstrap (Windows / VS Code)
├── README.md                   ← This file
│
├── services/
│   ├── Shared/                 ← Cross-cutting: contracts, middleware, messaging
│   │   ├── PayMesh.Shared.csproj
│   │   ├── Contracts/
│   │   │   ├── Enums.cs        ← PaymentStatus, Currency, event name constants
│   │   │   └── Events.cs       ← All DTO / event payloads
│   │   ├── Middleware/
│   │   │   ├── IdempotencyMiddleware.cs   ← Replay protection (Redis-backed)
│   │   │   └── ServiceAuthMiddleware.cs   ← M2M JWT validation + token helper
│   │   └── Messaging/
│   │       └── EventPublisher.cs          ← Publisher + BaseConsumer<T> with DLQ
│   │
│   ├── payments/               ← Authorization engine
│   │   ├── PayMesh.Payments.csproj
│   │   ├── Program.cs
│   │   ├── appsettings.json
│   │   ├── Dockerfile
│   │   ├── Controllers/PaymentsController.cs
│   │   ├── Services/PaymentService.cs
│   │   ├── Models/Payment.cs
│   │   └── Data/PaymentsDbContext.cs
│   │
│   ├── settlements/            ← Batch settlement + fee calculation
│   │   └── (same structure as payments)
│   │
│   ├── reversals/              ← Full / partial refunds
│   │   └── (same structure as payments)
│   │
│   └── reconciliation/         ← Two-way matching engine
│       └── (same structure as payments)
│
├── gateway/
│   └── kong.yml                ← Kong declarative config (routes, plugins)
│
└── infra/
    ├── postgres/
    │   └── init.sql            ← Creates 4 DBs + user on first PG start
    ├── rabbitmq/
    │   └── rabbitmq_setup.sh   ← Creates vhost, exchanges, queues, bindings
    └── k8s/
        ├── configmap.yaml      ← Non-secret config
        ├── secrets.yaml        ← Credentials (base64, dev only)
        ├── infrastructure.yaml ← PG StatefulSet, Redis, RabbitMQ
        └── services.yaml       ← 4 service Deployments + HPAs
```

---

## 4. Quick Start (Docker)

### Prerequisites
- **Docker Desktop** (running)
- **PowerShell 7+** (Windows) — or bash on Mac/Linux
- **.NET 8 SDK** (for local `dotnet` commands)

### Option A — PowerShell (Windows / VS Code)
```powershell
# Clone, then:
cd PayMesh-Core
.\setup.ps1              # builds images + starts stack + health checks
```

### Option B — Docker Compose directly
```bash
cd PayMesh-Core
docker compose up --build -d
```

### Verify
```bash
# Kong gateway should be live:
curl http://localhost:8000/api/v1/payments/authorize -X OPTIONS

# Individual Swagger UIs:
# Payments       → http://localhost:8080/swagger
# Settlements    → http://localhost:8081/swagger
# Reversals      → http://localhost:8082/swagger
# Reconciliation → http://localhost:8083/swagger

# RabbitMQ Management:
# http://localhost:15672  (guest / guest)
```

### Tear down
```powershell
.\setup.ps1 -Down
# or
docker compose down -v
```

---

## 5. Kubernetes Deployment

```bash
# 1. Create namespace
kubectl apply -f infra/k8s/configmap.yaml       # includes namespace

# 2. Secrets (edit values before applying in production!)
kubectl apply -f infra/k8s/secrets.yaml

# 3. Infrastructure (PG, Redis, RabbitMQ)
kubectl apply -f infra/k8s/infrastructure.yaml

# 4. Microservices + HPAs
kubectl apply -f infra/k8s/services.yaml

# 5. Verify
kubectl -n paymesh get pods -w
kubectl -n paymesh get hpa
```

> **Note:** The k8s manifests reference image tags like `paymesh-payments:latest`. In CI/CD, replace these with your registry path (e.g., `ghcr.io/you/paymesh-payments:sha-abc123`).

---

## 6. Service Contracts & API Reference

### 6.1 Payments — `POST /api/v1/payments/authorize`

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| PaymentId | UUID | Yes | Client-generated payment identifier |
| MerchantId | string | Yes | Merchant account ID |
| CustomerId | string | Yes | Customer account ID |
| Amount | decimal | Yes | Payment amount (must be > 0) |
| Currency | enum | Yes | ZAR, USD, EUR, GBP |
| Method | enum | Yes | BankTransfer, CardPayment, EFT, … |
| IdempotencyKey | string | Yes | UUID — sent via **X-Idempotency-Key** header |
| Metadata | map | No | Arbitrary key-value pairs (stored as JSONB) |

**Headers:**
```
X-Idempotency-Key:  <UUID>            ← REQUIRED
Authorization:      Bearer <token>    ← Service JWT
```

**Response (200):**
```json
{
  "Success": true,
  "Data": {
    "PaymentId": "...",
    "Status": "Authorized",
    "AuthorizationCode": "AUTH-A1B2C3D4E5F6",
    "ExpiresAt": "2025-02-04T12:00:00Z"
  },
  "TraceId": "correlation-uuid"
}
```

---

### 6.2 Settlements — `POST /api/v1/settlements`

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| SettlementId | UUID | Yes | Batch identifier |
| PaymentIds | UUID[] | Yes | Authorized payments to settle (≥ 1) |
| MerchantId | string | Yes | Must match the payments' merchant |
| TotalAmount | decimal | Yes | Sum of all payment amounts |
| Currency | enum | Yes | Must match all payment currencies |

**Response:** includes `FeeAmount`, `NetAmount`, and `BankReference` on success.

---

### 6.3 Reversals — `POST /api/v1/reversals`

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| ReversalId | UUID | Yes | Reversal identifier |
| OriginalPaymentId | UUID | Yes | The payment being reversed |
| Amount | decimal | Yes | Reversal amount (≤ original; partial OK) |
| Reason | string | Yes | Audit-required reason code |
| InitiatedBy | string | Yes | Operator ID or "system" |

**Additional endpoints:**
- `GET /api/v1/reversals/{id}` — single reversal
- `GET /api/v1/reversals/by-payment/{paymentId}` — all reversals for a payment

---

### 6.4 Reconciliation — `POST /api/v1/reconciliation/run`

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| ReconciliationId | UUID | Yes | Run identifier |
| MerchantId | string | Yes | Scope the run to one merchant |
| PeriodStart | datetime | Yes | Window start (UTC) |
| PeriodEnd | datetime | Yes | Window end (must be > PeriodStart) |

**Response:** full result including array of discrepancies, each classified as:
- `MISSING` — in our ledger, absent from bank statement
- `AMOUNT_MISMATCH` — amounts differ by > 0.01 ZAR
- `STATUS_MISMATCH` — status differs (e.g., we say SETTLED, bank says PENDING)
- `DUPLICATE` — in bank statement, not in our ledger

**Resolution:** `PATCH /api/v1/reconciliation/discrepancies/{id}/resolve`

---

## 7. Key Design Decisions

### 7.1 Database-per-Service
Each microservice owns its schema in its own PostgreSQL database. No shared tables, no cross-service JWTs for DB access. This means:
- Teams can deploy independently.
- Schema migrations never block another service.
- Failure in one DB does not cascade.

The trade-off is that cross-service queries require events or API calls — which is exactly what we want in a payment system.

### 7.2 Dual-Layer Idempotency
Idempotency is enforced at **two** layers:
1. **Middleware (Redis):** catches replays before they hit business logic. 24-hour TTL.
2. **Database (UNIQUE index on IdempotencyKey):** catches replays if Redis misses (eviction, network split).

In fintech, "at-least-once" processing without idempotency = duplicate payments. This cannot be optional.

### 7.3 Optimistic Concurrency (Version stamp)
Every entity has a `Version` column decorated with `[ConcurrencyToken]`. If two processes try to update the same payment simultaneously, EF Core throws `DbUpdateConcurrencyException`. The caller retries with fresh state. This prevents silent data corruption in a multi-replica deployment.

### 7.4 Dead-Letter Queue (DLQ)
Messages that fail 3 times are routed to `paymesh.dlq` via RabbitMQ's built-in `x-dead-letter-exchange`. An operator can inspect, fix, and replay them. In a payment system, silently dropping a message = lost money.

### 7.5 Typed Event Routing (No Magic Strings)
All RabbitMQ routing keys and queue names are defined in `PayMeshEvents` and `PayMeshQueues` static classes. Typos in routing keys are compile-time errors, not runtime mysteries.

### 7.6 Kong in DB-Less Mode
Kong reads its config from `kong.yml` on startup. No Kong DB to manage, no migration step. The config file is version-controlled and reviewed in PRs just like application code.

### 7.7 Environment-Variable Overrides
All `appsettings.json` values can be overridden via environment variables prefixed with `PAYMESH_`. This is how Docker Compose and Kubernetes inject the real connection strings without modifying config files.

---

## 8. Data Flow: End-to-End Payment Lifecycle

```
1. CLIENT sends POST /api/v1/payments/authorize
        │
        ▼
2. KONG validates rate limit, injects X-Request-Id, forwards to Payments
        │
        ▼
3. PAYMENTS middleware:
   a) ServiceAuth validates Bearer JWT
   b) Idempotency middleware checks Redis → cache miss (first request)
        │
        ▼
4. PaymentService.AuthorizeAsync():
   a) DB-layer idempotency check (UNIQUE on IdempotencyKey)
   b) Validates amount, merchantId
   c) Persists Payment in PENDING state
   d) Calls acquirer (simulated) → gets auth code
   e) Updates Payment → AUTHORIZED
   f) Publishes PaymentAuthorized event to RabbitMQ
        │
        ▼
5. Response cached in Redis (24h) → returned to client
        │
        ▼
6. CLIENT (or cron) sends POST /api/v1/settlements
        │  (includes the PaymentId from step 1)
        ▼
7. SETTLEMENTS:
   a) Calculates interchange (1.5%) + platform (0.3%) fees
   b) Calls bank settlement API (simulated)
   c) Publishes SettlementCompleted event
        │
        ▼
8. RECONCILIATION (triggered daily or on-demand):
   a) Pulls internal records (our DB)
   b) Pulls external records (bank statement — simulated)
   c) Runs matching engine
   d) Persists any discrepancies
   e) Publishes ReconciliationResult event

9. If client made a mistake → POST /api/v1/reversals
        │
        ▼
10. REVERSALS:
    a) Validates reversal window (30 days)
    b) Checks cumulative reversed amount ≤ original
    c) Calls bank refund API (simulated)
    d) Publishes ReversalCompleted event
```

---

## 9. Security Model

| Threat | Mitigation |
|--------|-----------|
| Replay attacks | Idempotency middleware + DB unique constraint |
| Unauthorized service calls | M2M JWT with issuer whitelist + audience check |
| Payload tampering | HTTPS at Kong; signature verification in JWT |
| Privilege escalation | Each service only sees its own DB; no shared schemas |
| Secret exposure | Secrets in k8s Secret objects; never in source code (dev values only) |
| DDoS / abuse | Kong rate limiting (global + per-endpoint) |
| Oversized payloads | Kong request-size limiting (10 MB max) |
| Silent data loss | DLQ for failed messages; optimistic concurrency for DB |

### Production Upgrades Needed:
- Replace symmetric JWT with asymmetric RS256 (or full OAuth2 client_credentials)
- Rotate signing keys via a secrets manager (Vault / AWS SM)
- Enable TLS between all inter-service calls (mTLS in k8s via Istio / Linkerd)
- Add PII encryption at rest (column-level) for customer data

---

## 10. Observability

### Structured Logging (Serilog)
Every service logs in structured JSON format with:
- `Service` — which microservice emitted the log
- `CorrelationId` — traces a request across service boundaries
- Request duration, status code, and route via `UseSerilogRequestLogging()`

### Health Checks
- Each service exposes `/health` → checked by Docker's `HEALTHCHECK` and k8s liveness/readiness probes
- Payments health checks include PostgreSQL connectivity

### Distributed Tracing (ready-to-wire)
Kong injects `X-Request-Id` on every request. Each service propagates this as `CorrelationId` through events. Swap in OpenTelemetry + Jaeger/Zipkin to get full flame graphs with zero code changes.

---

## 11. Scaling & Resilience

| Concern | How PayMesh Handles It |
|---------|----------------------|
| Horizontal scaling | Each service is stateless (state in PG/Redis). K8s HPA scales pods 2→5 on CPU. |
| Zero-downtime deploys | K8s RollingUpdate with `maxUnavailable: 0`. |
| Broker failure | RabbitMQ `AutomaticRecoveryEnabled` reconnects automatically. Durable queues survive restarts. |
| DB connection loss | EF Core connection pooling + health checks remove unhealthy pods from rotation. |
| Message loss | Persistent delivery mode (deliveryMode=2) + durable queues. DLQ for failed messages. |
| Split-brain | Optimistic concurrency prevents silent overwrites. Idempotency prevents duplicate processing. |

---

## 12. Production Checklist

- [ ] Replace `paymesh_dev` passwords with secrets manager (Vault / AWS SM)
- [ ] Swap simulated acquirer / bank calls with real HTTP clients (+ circuit breaker)
- [ ] Enable mTLS between services (Istio service mesh or Linkerd)
- [ ] Replace symmetric JWT signing with RS256 + JWKS rotation
- [ ] Add OpenTelemetry instrumentation (traces + metrics → Jaeger / Prometheus)
- [ ] Implement PCI-DSS compliant PAN / card data handling (tokenization)
- [ ] Add integration tests (Testcontainers for PG + RabbitMQ)
- [ ] Set up CI/CD pipeline (GitHub Actions → build → test → push to registry → k8s deploy)
- [ ] Configure Prometheus + Grafana dashboards (latency p95, error rate, queue depth)
- [ ] Add alerting (PagerDuty) on DLQ message count > 0
- [ ] Implement SARB / FSCA compliance audit logging (append-only event store)
- [ ] Load test with k6 or Gatling before production cutover

---

*PayMesh Core — built to the standard that South African financial infrastructure demands.*
