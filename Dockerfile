# Release-shaped Grimoire image. One image serves every role:
#   docker run grimoire-app:local            # web (default CMD)
#   docker run grimoire-app:local migrate    # one-shot platform migration
#   docker run grimoire-app:local worker     # durable job execution
#   docker run grimoire-app:local catalog-bootstrap [--force]   # inline seed import
# Build context rules live in .dockerignore (an allowlist).

# --- Vue build -------------------------------------------------------------
FROM node:24.16.0-alpine3.24 AS frontend
WORKDIR /src
ENV PNPM_HOME=/pnpm \
    COREPACK_ENABLE_DOWNLOAD_PROMPT=0
RUN corepack enable && corepack prepare pnpm@10.17.1 --activate

COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
COPY src/frontend/package.json src/frontend/package.json
RUN --mount=type=cache,id=grimoire-pnpm,target=/pnpm/store \
    pnpm install --frozen-lockfile --filter @grimoire/frontend --store-dir /pnpm/store

COPY src/frontend src/frontend
RUN pnpm --filter @grimoire/frontend run build \
 && node src/frontend/scripts/release.mjs stage src/frontend/dist /out/wwwroot

# --- .NET publish ----------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:11.0.100-alpine3.24 AS publish
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

COPY global.json .editorconfig ./
COPY src/backend/Directory.Build.props src/backend/Directory.Packages.props src/backend/
COPY src/backend/Grimoire.Server/Grimoire.Server.csproj src/backend/Grimoire.Server/
COPY src/backend/Grimoire.GameRules/Grimoire.GameRules.csproj src/backend/Grimoire.GameRules/
RUN --mount=type=cache,id=grimoire-nuget,target=/root/.nuget/packages \
    dotnet restore src/backend/Grimoire.Server/Grimoire.Server.csproj

COPY src/backend src/backend
# The server embeds the committed capability taxonomy from outside its project directory.
COPY scripts/rules-coverage/data/capability-taxonomy.json scripts/rules-coverage/data/
# No --no-restore: the NuGet cache mount is not part of the layer cache (CI's GHA
# cache never carries it), so publish must be able to restore into an empty mount.
RUN --mount=type=cache,id=grimoire-nuget,target=/root/.nuget/packages \
    dotnet publish src/backend/Grimoire.Server/Grimoire.Server.csproj \
      -c Release -p:UseAppHost=false -o /out/app

# --- Runtime ---------------------------------------------------------------
# ASP.NET Core runtime only: no SDK, no Node. Files stay root-owned and read-only
# to the non-root app user ($APP_UID, 1654, provided by the base image).
FROM mcr.microsoft.com/dotnet/aspnet:11.0.0-alpine3.24 AS runtime
WORKDIR /app
# DOTNET_TC_CallCountingDelayMs=0: the runtime normally holds back tiered recompilation while
# new methods are still being compiled, which at startup is the whole rules support snapshot
# build, so that build ran on unoptimized code. Without the delay it took 3.9 s instead of
# 7.4 s (speed-up-mechanic-glossary design Decision 11). Results are unchanged; which methods
# get optimized, and the profile their optimized code is built from, can differ.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_TC_CallCountingDelayMs=0
COPY --from=publish /out/app ./
COPY --from=frontend /out/wwwroot ./wwwroot
# The committed seed bundle that catalog-bootstrap and the seed refresh job read
# (Catalog:SeedDirectory resolves to /app/catalog-seed/mtg in the image).
COPY src/catalog-seed/mtg ./catalog-seed/mtg
# The worker's catalog cache mount point: a new named volume copies this directory's
# ownership, so the non-root app user can write it.
RUN mkdir -p /var/cache/grimoire/catalog && chown "$APP_UID" /var/cache/grimoire/catalog
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Grimoire.Server.dll"]
CMD ["web"]
