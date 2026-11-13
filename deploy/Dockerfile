# Build the React UI, then publish the ASP.NET API with the UI in wwwroot.
FROM node:22-alpine AS web-build
WORKDIR /src/web
COPY src/web/package.json src/web/pnpm-lock.yaml src/web/pnpm-workspace.yaml ./
RUN corepack enable && pnpm install --frozen-lockfile
COPY src/web ./
RUN pnpm build

FROM node:22-alpine AS admin-build
WORKDIR /src/admin
COPY src/admin/package.json src/admin/pnpm-lock.yaml src/admin/pnpm-workspace.yaml ./
RUN corepack enable && pnpm install --frozen-lockfile
COPY src/admin ./
RUN pnpm build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api-build
WORKDIR /src
COPY src/api ./api
COPY --from=web-build /src/web/dist ./api/wwwroot
COPY --from=admin-build /src/admin/dist ./api/wwwroot_admin
RUN dotnet restore api/SpectatorWeb.Api.csproj
RUN dotnet publish api/SpectatorWeb.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV SPECTATOR_LISTEN=0.0.0.0 \
    PORT=18743 \
    SPECTATOR_ADMIN_PORT=18744 \
    SPECTATOR_PROTOCOL_DIR=/data/protocol \
    SPECTATOR_HANDOFF_DIR=/data/handoff \
    SPECTATOR_DATA_DIR=/data/config \
    SPECTATOR_CACHE_PATH=/data/credentials/account.json \
    SPECTATOR_CREDENTIAL_KEY_FILE=/data/credentials/account.key \
    SPECTATOR_ACCOUNTS_DIR=/data/credentials/accounts \
    SPECTATOR_STATS_FILE=/data/stats/stats.json
RUN mkdir -p /data/stats /data/credentials /data/credentials/accounts /data/handoff
COPY --from=api-build /out ./
COPY data/protocol /data/protocol
COPY data/config /data/config
EXPOSE 18743 18744
ENTRYPOINT ["dotnet", "SpectatorWeb.Api.dll"]
