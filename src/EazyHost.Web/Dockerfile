FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG AGENT_VERSION=""
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/EazyHost.Core/EazyHost.Core.csproj src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/EazyHost.Infrastructure.csproj src/EazyHost.Infrastructure/
COPY src/EazyHost.Web/EazyHost.Web.csproj src/EazyHost.Web/
COPY src/EazyHost.HyperVAgent/EazyHost.HyperVAgent.csproj src/EazyHost.HyperVAgent/

RUN dotnet restore src/EazyHost.Web/EazyHost.Web.csproj
RUN dotnet restore src/EazyHost.HyperVAgent/EazyHost.HyperVAgent.csproj -r win-x64

COPY src/EazyHost.Core/ src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/ src/EazyHost.Infrastructure/
COPY src/EazyHost.Web/ src/EazyHost.Web/
COPY src/EazyHost.HyperVAgent/ src/EazyHost.HyperVAgent/

RUN dotnet publish src/EazyHost.Web/EazyHost.Web.csproj -c Release -o /app/publish /p:UseAppHost=false

RUN BASE_VER=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/EazyHost.HyperVAgent/EazyHost.HyperVAgent.csproj | head -n 1); \
    AGENT_VER="${AGENT_VERSION:-${BASE_VER:-1.1.0}-$(date -u +%Y%m%d%H%M)}"; \
    echo "Packaging EazyHost.HyperVAgent version ${AGENT_VER}..." && \
    dotnet publish src/EazyHost.HyperVAgent/EazyHost.HyperVAgent.csproj \
      -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=true \
      -p:InformationalVersion="${AGENT_VER}" \
      -p:AgentBuildVersion="${AGENT_VER}" \
      -p:PackageZipOutputDir="/app/publish/agents/" \
      -o /tmp/hyperv-agent-publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV EnableHttpsRedirection=false
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "EazyHost.Web.dll"]
