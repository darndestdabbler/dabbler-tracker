FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore from nuget.org only, as on the host.
COPY nuget.config .

# Copy csproj files first for layer-cache-friendly restore.
COPY src/Dabbler.Tracker.Shared/Dabbler.Tracker.Shared.csproj     src/Dabbler.Tracker.Shared/
COPY src/Dabbler.Tracker.Domain/Dabbler.Tracker.Domain.csproj     src/Dabbler.Tracker.Domain/
COPY src/Dabbler.Tracker.Drafting/Dabbler.Tracker.Drafting.csproj src/Dabbler.Tracker.Drafting/
COPY src/Dabbler.Tracker.Api/Dabbler.Tracker.Api.csproj           src/Dabbler.Tracker.Api/
RUN dotnet restore src/Dabbler.Tracker.Api/Dabbler.Tracker.Api.csproj

# Copy source and publish.
COPY src/Dabbler.Tracker.Shared/   src/Dabbler.Tracker.Shared/
COPY src/Dabbler.Tracker.Domain/   src/Dabbler.Tracker.Domain/
COPY src/Dabbler.Tracker.Drafting/ src/Dabbler.Tracker.Drafting/
COPY src/Dabbler.Tracker.Api/      src/Dabbler.Tracker.Api/
# The Api embeds the renderer Web serves, for its validation code.
COPY src/Dabbler.Tracker.Web/wwwroot/renderer/ src/Dabbler.Tracker.Web/wwwroot/renderer/
RUN dotnet publish src/Dabbler.Tracker.Api/Dabbler.Tracker.Api.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "Dabbler.Tracker.Api.dll"]
