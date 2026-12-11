# syntax=docker/dockerfile:1.20
# Stage 1: Base runtime (Alpine for smaller size)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app
EXPOSE 5000

# ICU with full locale data, so the admin UI's languages (en-US, ru-RU, uk-UA) exist as cultures
# and dates and numbers follow the chosen language. The Alpine image runs in globalization-invariant
# mode otherwise, which supports no culture except the invariant one.
# tzdata provides the IANA time zones that the dashboard shows times in (each viewer's browser time
# zone) and that the backup time zone setting names; the base image has none besides UTC.
RUN apk add --no-cache icu-libs icu-data-full tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

# Create non-root user
RUN adduser --disabled-password --home /app --gecos '' farmer && chown -R farmer /app
USER farmer

# Stage 2: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy solution and project files first (better caching). --parents keeps each project file
# in its own folder, so bot projects referenced by BotFarm.csproj are picked up automatically.
COPY ["Directory.Packages.props", "./"]
COPY ["Directory.Build.props", "./"]
COPY --parents **/*.csproj ./

# Restore dependencies (cached if project files don't change)
RUN dotnet restore "BotFarm/BotFarm.csproj"

# Copy remaining source code
COPY . .

# Stage 3: Publish 
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/BotFarm"

RUN dotnet publish "BotFarm.csproj" \
    -c $BUILD_CONFIGURATION \
    -o /app/publish \
    /p:UseAppHost=false

# Stage 4: Final runtime image
FROM base AS final
WORKDIR /app

# Create the data folder (backups, logs, temporary files, sign-in keys). A new named volume mounted
# here copies this folder's ownership, so the app can write to it as "farmer".
USER root
RUN mkdir -p /app/data && \
    chown -R farmer:farmer /app/data
USER farmer

# Copy published application
COPY --from=publish --chown=farmer:farmer /app/publish .

# Health check
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget --no-verbose --tries=1 --spider http://localhost:5000/healthz || exit 1

# Environment variables
ENV ASPNETCORE_URLS=http://+:5000 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_EnableDiagnostics=0 \
    DataPath=/app/data

ENTRYPOINT ["dotnet", "BotFarm.dll"]