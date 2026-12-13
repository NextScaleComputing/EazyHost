FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/EazyHost.Core/EazyHost.Core.csproj src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/EazyHost.Infrastructure.csproj src/EazyHost.Infrastructure/
COPY src/EazyHost.Web/EazyHost.Web.csproj src/EazyHost.Web/

RUN dotnet restore src/EazyHost.Web/EazyHost.Web.csproj

COPY src/EazyHost.Core/ src/EazyHost.Core/
COPY src/EazyHost.Infrastructure/ src/EazyHost.Infrastructure/
COPY src/EazyHost.Web/ src/EazyHost.Web/

RUN dotnet publish src/EazyHost.Web/EazyHost.Web.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV EnableHttpsRedirection=false
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "EazyHost.Web.dll"]
