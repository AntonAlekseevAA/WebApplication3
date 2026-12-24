# Этап 1: Сборка и публикация
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Сначала копируем только .csproj файлы для кэширования слоя dotnet restore
COPY ["OrderService.Api/OrderService.Api.csproj", "src/OrderService.Api/"]
COPY ["OrderService.Application/OrderService.Application.csproj", "src/OrderService.Application/"]
COPY ["OrderService.Domain/OrderService.Domain.csproj", "src/OrderService.Domain/"]
COPY ["OrderService.Infrastructure/OrderService.Infrastructure.csproj", "src/OrderService.Infrastructure/"]

RUN dotnet restore "src/OrderService.Api/OrderService.Api.csproj"

RUN apt-get update && apt-get install -y unzip curl \
 && curl -sSL https://aka.ms/getvsdbgsh | bash /dev/stdin -v latest -l /vsdbg


# Копируем весь остальной исходный код и собираем релиз
COPY . .
WORKDIR "/src/OrderService.Api"
RUN dotnet publish "OrderService.Api.csproj" -c Debug -o /app/publish /p:UseAppHost=false

# Этап 2: Финальный легкий runtime-образ
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# В .NET 10 стандартный порт контейнера — 8080 (запускается под non-root пользователем app)
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "OrderService.Api.dll"]