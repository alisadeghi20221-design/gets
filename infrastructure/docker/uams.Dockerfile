# Build context: repository root
FROM node:22-bookworm-slim AS frontend
WORKDIR /src/products/uams/frontend
COPY products/uams/frontend/package*.json ./
RUN npm ci --legacy-peer-deps --no-audit --no-fund
COPY products/uams/frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Packages.props ./
COPY products/uams/backend/src/Host/Uams.Host.csproj products/uams/backend/src/Host/
RUN dotnet restore products/uams/backend/src/Host/Uams.Host.csproj
COPY products/uams/backend/src/Host/ products/uams/backend/src/Host/
COPY --from=frontend /src/products/uams/backend/src/Host/wwwroot/app/ products/uams/backend/src/Host/wwwroot/app/
RUN dotnet publish products/uams/backend/src/Host/Uams.Host.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --create-home --uid 10001 uams \
    && mkdir -p /var/lib/uams/checkpoints /var/lib/uams/keys /var/lib/uams/dataprotection \
    && chown -R uams:uams /var/lib/uams
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0 \
    DataProtection__KeysPath=/var/lib/uams/dataprotection
USER uams
VOLUME ["/var/lib/uams/checkpoints", "/var/lib/uams/keys", "/var/lib/uams/dataprotection"]
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --retries=8 CMD curl -fsS http://127.0.0.1:8080/health/ready || exit 1
ENTRYPOINT ["/bin/sh", "-c", "i=0; until dotnet Uams.Host.dll --migrate; do i=$((i+1)); if [ \"$i\" -ge 12 ]; then echo 'migration failed after retries' >&2; exit 1; fi; sleep 3; done; exec dotnet Uams.Host.dll"]
