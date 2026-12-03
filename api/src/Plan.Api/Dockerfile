# Image de Plan.Api. Le contexte de construction est la RACINE DU DEPOT Plans, avec le
# sous-module Commun initialise (git submodule update --init) :
#
#   docker build -f api/src/Plan.Api/Dockerfile .
#
# Railway lit railway.json (racine) et fait la meme chose. Les .csproj sont copies avant le
# code : la couche de restauration reste en cache tant qu'aucune dependance ne change.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

# Commun.slnx sert de temoin a api/Directory.Build.props pour choisir le sous-module.
COPY Commun/NuGet.config Commun/Directory.Packages.props Commun/Directory.Build.props Commun/Commun.slnx Commun/
COPY Commun/src/Commun.Donnees/Commun.Donnees.csproj Commun/src/Commun.Donnees/
COPY Commun/src/Commun.Authentification/Commun.Authentification.csproj Commun/src/Commun.Authentification/
COPY api/NuGet.config api/Directory.Packages.props api/Directory.Build.props api/
COPY api/src/Plan.Api/Plan.Api.csproj api/src/Plan.Api/
RUN dotnet restore api/src/Plan.Api/Plan.Api.csproj

COPY Commun/src/ Commun/src/
COPY api/src/ api/src/
RUN dotnet publish api/src/Plan.Api/Plan.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# curl sert uniquement au HEALTHCHECK.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .
# Database:MigrationsPath = db/migrations, relatif au binaire.
COPY api/db/migrations ./db/migrations

ENV PORT=8080
EXPOSE 8080
USER $APP_UID

HEALTHCHECK --interval=5s --timeout=3s --start-period=30s --retries=20 \
    CMD curl --fail --silent "http://127.0.0.1:${PORT}/health" || exit 1

# Forme shell : l'hebergeur impose son PORT a l'execution. « $@ » laisse passer --migrate-only.
ENTRYPOINT ["/bin/sh", "-c", "export ASPNETCORE_URLS=\"http://+:${PORT:-8080}\"; exec dotnet Plan.Api.dll \"$@\"", "plan"]
