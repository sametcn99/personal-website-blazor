# Frontend asset build stage
FROM oven/bun:1.5.0@sha256:01967713f1169462f5d7a800801b3371a1061262bb44b9425a9049cee5d8eed8 AS assets
ENV GOMAXPROCS=1
WORKDIR /src

COPY package.json bun.lock ./
RUN bun install --frozen-lockfile
COPY scripts/build-client.mjs scripts/editor.mjs ./scripts/
COPY wwwroot ./wwwroot
RUN bun run build:assets

# .NET build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
ENV DOTNET_PROCESSOR_COUNT=1
WORKDIR /src

# Copy project file and restore
COPY personal-website-blazor.csproj global.json ./
RUN dotnet restore --use-current-runtime -p:UseAppHost=false --disable-parallel

# Copy everything else and publish
COPY . .
COPY --from=assets /src/wwwroot/dist ./wwwroot/dist
RUN dotnet publish "personal-website-blazor.csproj" -c Release -o /app/publish --use-current-runtime --no-self-contained --no-restore -m:1 /p:UseSharedCompilation=false /p:UseAppHost=false /p:SkipClientAssetBuild=true
RUN test -s /app/publish/wwwroot/_framework/blazor.web.js

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && install -d -o app -g app -m 0700 /app/data-protection-keys /app/media-cache

EXPOSE 8080

VOLUME ["/app/data-protection-keys"]

# Copy published app
COPY --from=build /app/publish .

# Production settings
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_hostBuilder__reloadConfigOnChange=false
ENV PORT=8080
ENV TrustedProxies=coolify-proxy
ENV Media__CachePath=/app/media-cache
ENV Activity__CachePath=/app/media-cache/activity
ENV DataProtection__KeysPath=/app/data-protection-keys

USER app
RUN dotnet personal-website-blazor.dll --validate-content

HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl --fail --silent "http://localhost:${PORT:-8080}/health/ready" || exit 1

ENTRYPOINT ["/bin/sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-8080} exec dotnet personal-website-blazor.dll"]
