FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/EazyHost.Core/EazyHost.Core.csproj src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/EazyHost.Infrastructure.csproj src/EazyHost.Infrastructure/
COPY src/EazyHost.Api/EazyHost.Api.csproj src/EazyHost.Api/

RUN dotnet restore src/EazyHost.Api/EazyHost.Api.csproj

COPY src/EazyHost.Core/ src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/ src/EazyHost.Infrastructure/
COPY src/EazyHost.Api/ src/EazyHost.Api/

RUN dotnet publish src/EazyHost.Api/EazyHost.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV EnableHttpsRedirection=false
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "EazyHost.Api.dll"]
