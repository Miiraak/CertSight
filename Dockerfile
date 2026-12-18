ARG DOTNET_SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0@sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa
ARG DOTNET_ASPNET_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0@sha256:a84a78a01d38f9fe54058562a507c0fc24f9193625a4d3df124755a985d14d72
ARG DOTNET_RUNTIME_DEPS_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:10.0@sha256:ab9c4d291fcbc3f644254386d417e41e7a49f84f0c8ea44df75fce346709245b

FROM ${DOTNET_SDK_IMAGE} AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY .config/dotnet-tools.json .config/dotnet-tools.json
COPY src/CertSight.Core/CertSight.Core.csproj src/CertSight.Core/
COPY src/CertSight.Infrastructure/CertSight.Infrastructure.csproj src/CertSight.Infrastructure/
COPY src/CertSight.Web/CertSight.Web.csproj src/CertSight.Web/
COPY src/CertSight.Worker/CertSight.Worker.csproj src/CertSight.Worker/
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore src/CertSight.Web/CertSight.Web.csproj \
    && dotnet restore src/CertSight.Worker/CertSight.Worker.csproj
COPY . .
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/CertSight.Web/CertSight.Web.csproj --configuration Release --no-restore --output /out/web \
    && dotnet publish src/CertSight.Worker/CertSight.Worker.csproj --configuration Release --no-restore --output /out/worker

FROM build AS migration-build
ARG TARGETARCH
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet tool restore \
    && case "$TARGETARCH" in \
        amd64) rid=linux-x64 ;; \
        arm64) rid=linux-arm64 ;; \
        *) echo "Unsupported target architecture: $TARGETARCH" >&2; exit 1 ;; \
    esac \
    && dotnet ef migrations bundle \
        --project src/CertSight.Infrastructure \
        --startup-project src/CertSight.Web \
        --configuration Release \
        --target-runtime "$rid" \
        --self-contained \
        --output /out/migrate/certsight-migrate

FROM ${DOTNET_ASPNET_IMAGE} AS web
ARG APP_UID=1654
ARG VERSION=0.0.0-local
ARG SOURCE=https://github.com/Miiraak/CertSight
ARG REVISION=unknown
ENV ASPNETCORE_HTTP_PORTS=8080
WORKDIR /app
RUN mkdir -p /var/lib/certsight/keys \
    && chown -R "$APP_UID:$APP_UID" /var/lib/certsight
COPY --from=build --chown=$APP_UID:$APP_UID /out/web/ ./
USER $APP_UID
EXPOSE 8080
LABEL org.opencontainers.image.version=$VERSION \
    org.opencontainers.image.source=$SOURCE \
    org.opencontainers.image.revision=$REVISION
ENTRYPOINT ["dotnet", "CertSight.Web.dll"]

FROM ${DOTNET_ASPNET_IMAGE} AS worker
ARG APP_UID=1654
ARG VERSION=0.0.0-local
ARG SOURCE=https://github.com/Miiraak/CertSight
ARG REVISION=unknown
WORKDIR /app
RUN mkdir -p /var/lib/certsight/keys \
    && chown -R "$APP_UID:$APP_UID" /var/lib/certsight
COPY --from=build --chown=$APP_UID:$APP_UID /out/worker/ ./
USER $APP_UID
LABEL org.opencontainers.image.version=$VERSION \
    org.opencontainers.image.source=$SOURCE \
    org.opencontainers.image.revision=$REVISION
ENTRYPOINT ["dotnet", "CertSight.Worker.dll"]

FROM ${DOTNET_RUNTIME_DEPS_IMAGE} AS migrate
ARG APP_UID=1654
ARG VERSION=0.0.0-local
ARG SOURCE=https://github.com/Miiraak/CertSight
ARG REVISION=unknown
WORKDIR /app
COPY --from=migration-build --chown=$APP_UID:$APP_UID /out/migrate/certsight-migrate ./
USER $APP_UID
LABEL org.opencontainers.image.version=$VERSION \
    org.opencontainers.image.source=$SOURCE \
    org.opencontainers.image.revision=$REVISION
ENTRYPOINT ["/app/certsight-migrate"]
