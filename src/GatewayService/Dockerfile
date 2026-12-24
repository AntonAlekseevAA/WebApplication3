FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Копируем оба .csproj, чтобы dotnet restore подтянул зависимости и проект контрактов
COPY ["src/GatewayService/GatewayService.csproj", "src/GatewayService/"]
COPY ["src/OrderService.Contracts/OrderService.Contracts.csproj", "src/OrderService.Contracts/"]
RUN dotnet restore "./src/GatewayService/GatewayService.csproj"

COPY . .
WORKDIR "/src/src/GatewayService"
RUN dotnet build "./GatewayService.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./GatewayService.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "GatewayService.dll"]