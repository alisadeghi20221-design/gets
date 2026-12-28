# Build context: repository root
FROM node:22-bookworm-slim AS frontend
WORKDIR /src/products/webgis/frontend
COPY products/webgis/frontend/package*.json ./
RUN npm ci --legacy-peer-deps --no-audit --no-fund
COPY products/webgis/frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Packages.props ./
COPY products/webgis/backend/src/Host/WebGis.Host.csproj products/webgis/backend/src/Host/
RUN dotnet restore products/webgis/backend/src/Host/WebGis.Host.csproj
COPY products/webgis/backend/src/Host/ products/webgis/backend/src/Host/
COPY --from=frontend /src/products/webgis/backend/src/Host/wwwroot/app/ products/webgis/backend/src/Host/wwwroot/app/
RUN dotnet publish products/webgis/backend/src/Host/WebGis.Host.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN ok=0; for i in 1 2 3 4 5 6 7 8; do apt-get update -o Acquire::Retries=5 && apt-get install -y --no-install-recommends -o Acquire::Retries=5 curl ca-certificates gdal-bin mdbtools odbc-mdbtools libfontconfig1 && { ok=1; break; }; sleep 3; done; [ "$ok" = 1 ] \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --create-home --uid 10002 webgis \
    && mkdir -p /var/lib/webgis/dataprotection \
    && chown -R webgis:webgis /home/webgis /var/lib/webgis
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_HTTP_PORTS=8081 \
    DOTNET_EnableDiagnostics=0
USER webgis
EXPOSE 8081
HEALTHCHECK --interval=15s --timeout=5s --retries=8 CMD curl -fsS http://127.0.0.1:8081/health/ready || exit 1
ENTRYPOINT ["/bin/sh", "-c", "i=0; until dotnet WebGis.Host.dll --migrate; do i=$((i+1)); if [ \"$i\" -ge 12 ]; then echo 'migration failed after retries' >&2; exit 1; fi; sleep 3; done; exec dotnet WebGis.Host.dll"]
