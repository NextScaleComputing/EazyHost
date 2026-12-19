FROM docker:27-cli AS docker-cli

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/EazyHost.Core/EazyHost.Core.csproj src/EazyHost.Core/
COPY src/EazyHost.DockerAgent/EazyHost.DockerAgent.csproj src/EazyHost.DockerAgent/
RUN dotnet restore src/EazyHost.DockerAgent/EazyHost.DockerAgent.csproj

COPY src/EazyHost.Core/ src/EazyHost.Core/
COPY src/EazyHost.DockerAgent/ src/EazyHost.DockerAgent/
RUN dotnet publish src/EazyHost.DockerAgent/EazyHost.DockerAgent.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Copy Docker CLI and Docker Compose v2 plugin
COPY --from=docker-cli /usr/local/bin/docker /usr/local/bin/docker
COPY --from=docker-cli /usr/local/libexec/docker/cli-plugins/docker-compose /usr/local/libexec/docker/cli-plugins/docker-compose

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8543 \
    DockerAgent__StacksBasePath=/opt/eazyhost/stacks

EXPOSE 8543

ENTRYPOINT ["dotnet", "EazyHost.DockerAgent.dll"]

