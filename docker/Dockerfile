# One Dockerfile, four deployables (Forge pattern).
#   api       : ASP.NET Core 10 public ingress + query engine + Next.js static assets
#   web       : Next.js 16 SSR server for the public site
#   admin-api : ASP.NET Core 10 admin ingress + analytics/control API + admin static assets
#   admin-web : Next.js 16 SSR server for the admin console

ARG NODE_IMAGE=node:24-alpine
ARG DOTNET_SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG DOTNET_RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0
ARG PNPM_VERSION=11.26.0
ARG NPM_REGISTRY=https://registry.npmjs.org

# ---------------------------------------------------------------------------
# Frontend build
# ---------------------------------------------------------------------------
FROM ${NODE_IMAGE} AS node-base

ARG PNPM_VERSION
ARG NPM_REGISTRY

ENV PNPM_HOME=/pnpm \
    PATH=/pnpm:/pnpm/bin:$PATH \
    NEXT_TELEMETRY_DISABLED=1

RUN npm install --global pnpm@${PNPM_VERSION} --registry=${NPM_REGISTRY} \
 && pnpm config set store-dir /pnpm/store --global \
 && pnpm config set registry ${NPM_REGISTRY} --global

WORKDIR /repo

FROM node-base AS node-deps
ARG NPM_REGISTRY

COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
COPY apps/web/package.json apps/web/package.json
COPY apps/admin/package.json apps/admin/package.json

RUN --mount=type=cache,id=pnpm-store,target=/pnpm/store \
    pnpm install --frozen-lockfile --registry=${NPM_REGISTRY}

FROM node-deps AS web-build
COPY apps/web/ apps/web/
RUN pnpm --filter @spectator/web build

FROM node-deps AS admin-build
COPY apps/admin/ apps/admin/
RUN pnpm --filter @spectator/admin build

# ---------------------------------------------------------------------------
# Next.js runtime images (SSR only; static assets are served by ASP.NET Core)
# ---------------------------------------------------------------------------
FROM ${NODE_IMAGE} AS web

WORKDIR /app
ENV NODE_ENV=production \
    PORT=3000 \
    HOSTNAME=0.0.0.0

COPY --from=web-build --chown=node:node /repo/apps/web/.next/standalone/ ./
COPY --from=web-build --chown=node:node /repo/apps/web/public/ ./apps/web/public/

USER node
EXPOSE 3000
CMD ["node", "apps/web/server.js"]

FROM ${NODE_IMAGE} AS admin-web

WORKDIR /app
ENV NODE_ENV=production \
    PORT=3000 \
    HOSTNAME=0.0.0.0

COPY --from=admin-build --chown=node:node /repo/apps/admin/.next/standalone/ ./
COPY --from=admin-build --chown=node:node /repo/apps/admin/public/ ./apps/admin/public/

USER node
EXPOSE 3000
CMD ["node", "apps/admin/server.js"]

# ---------------------------------------------------------------------------
# ASP.NET Core 10 builds
# ---------------------------------------------------------------------------
FROM ${DOTNET_SDK_IMAGE} AS api-build

WORKDIR /src

COPY global.json Directory.Build.props ./
COPY server/Spectator.Shared/Spectator.Shared.csproj server/Spectator.Shared/
COPY server/Spectator.Api/Spectator.Api.csproj server/Spectator.Api/

RUN dotnet restore server/Spectator.Api/Spectator.Api.csproj

COPY server/Spectator.Shared/ server/Spectator.Shared/
COPY server/Spectator.Api/ server/Spectator.Api/

RUN dotnet publish server/Spectator.Api/Spectator.Api.csproj \
    --configuration Release \
    --output /publish \
    --no-restore \
    /p:UseAppHost=false

FROM ${DOTNET_SDK_IMAGE} AS admin-api-build

WORKDIR /src

COPY global.json Directory.Build.props ./
COPY server/Spectator.Shared/Spectator.Shared.csproj server/Spectator.Shared/
COPY server/Spectator.Admin.Api/Spectator.Admin.Api.csproj server/Spectator.Admin.Api/

RUN dotnet restore server/Spectator.Admin.Api/Spectator.Admin.Api.csproj

COPY server/Spectator.Shared/ server/Spectator.Shared/
COPY server/Spectator.Admin.Api/ server/Spectator.Admin.Api/

RUN dotnet publish server/Spectator.Admin.Api/Spectator.Admin.Api.csproj \
    --configuration Release \
    --output /publish \
    --no-restore \
    /p:UseAppHost=false

# ---------------------------------------------------------------------------
# Public ingress: API + protocol/config + Next.js static assets
# ---------------------------------------------------------------------------
FROM ${DOTNET_RUNTIME_IMAGE} AS api

WORKDIR /app

COPY --from=api-build /publish/ ./
COPY --from=web-build /repo/apps/web/public/ ./wwwroot/
COPY --from=web-build /repo/apps/web/.next/static/ ./wwwroot/_next/static/
COPY data/protocol/ ./data/protocol/
COPY data/config/ ./data/config/

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    WebIngress__SsrUpstream=http://web:3000/ \
    Spectator__DataDirectory=/data \
    Spectator__ProtocolDirectory=/app/data/protocol \
    Spectator__ConfigDirectory=/app/data/config

RUN mkdir -p /data && chown app:app /data

EXPOSE 8080
USER app

ENTRYPOINT ["dotnet", "Spectator.Api.dll"]

# ---------------------------------------------------------------------------
# Admin ingress: Admin API + admin static assets (lightweight, no protocol DLL)
# ---------------------------------------------------------------------------
FROM ${DOTNET_RUNTIME_IMAGE} AS admin-api

WORKDIR /app

COPY --from=admin-api-build /publish/ ./
COPY --from=admin-build /repo/apps/admin/public/ ./wwwroot/
COPY --from=admin-build /repo/apps/admin/.next/static/ ./wwwroot/_next/static/

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    WebIngress__SsrUpstream=http://admin-web:3000/ \
    Spectator__DataDirectory=/data \
    Spectator__InternalApiUrl=http://api:8080

RUN mkdir -p /data && chown app:app /data

EXPOSE 8080
USER app

ENTRYPOINT ["dotnet", "Spectator.Admin.Api.dll"]
