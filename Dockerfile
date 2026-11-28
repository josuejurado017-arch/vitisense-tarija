# VitiSense Tarija - Backend .NET 8 (API + frontend compilado en /public) para Render
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY backend/VitiSense.Api/VitiSense.Api.csproj backend/VitiSense.Api/
RUN dotnet restore backend/VitiSense.Api/VitiSense.Api.csproj

COPY backend/VitiSense.Api/ backend/VitiSense.Api/
RUN dotnet publish backend/VitiSense.Api/VitiSense.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# WebRootPath = "public": el frontend Angular compilado no entra en dotnet publish por defecto
COPY backend/VitiSense.Api/public/ ./public/

ENV ASPNETCORE_URLS=http://0.0.0.0:10000 \
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 10000

ENTRYPOINT ["dotnet", "VitiSense.Api.dll"]
