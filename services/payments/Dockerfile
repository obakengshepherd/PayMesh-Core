# ─── Stage 1: Restore dependencies (cached layer) ─────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS restore
WORKDIR /app

# Copy shared project first — it rarely changes, so Docker caches the restore
COPY services/Shared/PayMesh.Shared.csproj   shared/PayMesh.Shared.csproj
COPY services/payments/PayMesh.Payments.csproj            payments/PayMesh.Payments.csproj

RUN dotnet restore payments/PayMesh.Payments.csproj

# ─── Stage 2: Build ─────────────────────────────────────────────────────────
FROM restore AS build
WORKDIR /app

# Copy source files
COPY services/Shared/            shared/
COPY services/payments/             payments/

RUN dotnet build payments/PayMesh.Payments.csproj -c Release -o /app/out --no-restore

# ─── Stage 3: Final runtime image (minimal) ────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Security: don't run as root
RUN groupadd -r paymesh && useradd -r -g paymesh paymesh
USER paymesh

# Copy only the build output
COPY --from=build /app/out .

# Health-check endpoint (used by k8s liveness probe AND docker-compose)
HEALTHCHECK --interval=30s --timeout=5s --retries=3 \
  CMD curl -sf http://localhost:8080/health || exit 1

EXPOSE 8080
ENTRYPOINT ["dotnet", "PayMesh.Payments.dll"]
