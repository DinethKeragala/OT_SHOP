# syntax=docker/dockerfile:1
# One Dockerfile for every service and the gateway (ADR-0016). SERVICE is the project name:
#   docker build --build-arg SERVICE=ProductService OrderManagementPlatform
# docker-compose.yml at the repo root builds them all.

# The runtime. Visual Studio uses only this stage when debugging, and mounts the locally built project on /app.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ARG SERVICE
ENV SERVICE=$SERVICE
# IdentityService writes its development signing key here (ADR-0013); a volume mounted on it inherits this owner.
RUN mkdir keys && chown "$APP_UID" keys
USER $APP_UID
EXPOSE 8080
# The image has no curl or wget, so bash makes the request.
HEALTHCHECK --interval=5s --timeout=5s --start-period=60s --retries=10 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
# exec makes dotnet process 1, so it receives the stop signal and shuts down cleanly.
ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE.dll\""]

# Shared by all images: packages are restored again only when a .csproj changes.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS restore
WORKDIR /src
COPY --parents */*.csproj ./
RUN set -e; for project in */*.csproj; do dotnet restore "$project"; done

FROM restore AS publish
ARG SERVICE
COPY . .
RUN dotnet publish "$SERVICE/$SERVICE.csproj" -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM base AS final
COPY --from=publish /app/publish .
