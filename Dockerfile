# syntax=docker/dockerfile:1

# Minified copies of the web scripts and styles (scripts/minify-assets.mjs), served outside Development.
FROM node:22-alpine AS assets
WORKDIR /src
RUN npm install --no-save --no-audit --no-fund esbuild@0.25
COPY scripts/minify-assets.mjs scripts/
COPY wwwroot/js wwwroot/js
COPY wwwroot/css wwwroot/css
RUN node scripts/minify-assets.mjs

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY ProMapCargo.Api.csproj .
COPY OfflineRouting/ProMapCargo.OfflineRouting.csproj OfflineRouting/

RUN dotnet restore ProMapCargo.Api.csproj

COPY . .

RUN dotnet publish ProMapCargo.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore


FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 curl \
    && rm -rf /var/lib/apt/lists/*

# Production unless the compose file says otherwise (docker-compose.yml sets Development).
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_gcServer=1
ENV DOTNET_GCHeapHardLimitPercent=75

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=120s --retries=3     CMD curl -fsS http://localhost:8080/health || exit 1

COPY --from=build /app/publish .
COPY --from=assets /src/wwwroot/js ./wwwroot/js
COPY --from=assets /src/wwwroot/css ./wwwroot/css

ENTRYPOINT ["dotnet", "ProMapCargo.Api.dll"]
