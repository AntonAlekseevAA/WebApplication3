# Этап 1: Сборка и публикация
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Сначала копируем только .csproj файлы для кэширования слоя dotnet restore
# (пути указаны относительно корня репозитория, т.к. context: .)
COPY ["src/OrderService.Api/OrderService.Api.csproj", "src/OrderService.Api/"]
COPY ["src/OrderService.Application/OrderService.Application.csproj", "src/OrderService.Application/"]
COPY ["src/OrderService.Domain/OrderService.Domain.csproj", "src/OrderService.Domain/"]
COPY ["src/OrderService.Infrastructure/OrderService.Infrastructure.csproj", "src/OrderService.Infrastructure/"]
COPY ["src/OrderService.Contracts/OrderService.Contracts.csproj", "src/OrderService.Contracts/"]

RUN dotnet restore "src/OrderService.Api/OrderService.Api.csproj"

# Копируем весь остальной исходный код и собираем Release
COPY . .
WORKDIR "/src/src/OrderService.Api"
RUN dotnet publish "OrderService.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Этап 2: Финальный лёгкий runtime-образ
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "OrderService.Api.dll"]
