# AI Intake & Order Routing Platform (.NET 10 + ONNX)

Микросервисная платформа для приёма, ML-классификации и отказоустойчивой маршрутизации входящих заявок. Проект спроектирован с фокусом на гарантию доставки сообщений, двухуровневую идемпотентность, ролевую модель доступа (OIDC/RBAC), сквозную наблюдаемость и предсказуемую производительность под нагрузкой.

## Архитектура системы

```mermaid
flowchart LR
    Client([Client / Scalar UI]) <-->|OIDC Auth Code + PKCE| KC[(Keycloak IdP)]
    Client -->|HTTP + JWT Bearer + Idempotency-Key| GW[GatewayService .NET 10]
    GW -.->|JWKS / Token Validation| KC
    GW -->|1. Atomic Save| PG1[(PostgreSQL Gateway)]
    PG1 -->|2. Transactional Outbox| Worker[Outbox Background Worker]
    Worker -->|3. Dynamic Batching gRPC/HTTP| ML[Python ML Service ONNX]
    Worker -->|4. Polly Retry + Circuit Breaker| OS[OrderService .NET 10]
    OS -->|Atomic Save| PG2[(PostgreSQL Orders)]
    OS <-->|Async Events| RMQ[[RabbitMQ / MassTransit]]
    GW <-->|Status Sync| RMQ
    GW -.->|Traces & Logs| OTEL[OpenTelemetry + Seq]
    OS -.->|Traces & Logs| OTEL

```


* Основные компоненты:

    • GatewayService (.NET 10, Minimal API, EF Core): точка входа для приёма одиночных (/classify), пакетных (/classify/batch) заявок, управления ручной модерацией (/intake/{id}/resolve) и обслуживания ключей идемпотентности (/admin/idempotency/expired). Обеспечивает валидацию JWT, ролевую авторизацию, атомарное сохранение в PostgreSQL и фоновую обработку через паттерн Transactional Outbox.

    • Keycloak (Identity Provider): централизованный провайдер аутентификации и авторизации (OpenID Connect, Authorization Code Flow + PKCE) с преднастроенным realm-импортом, клиентом для Scalar OpenAPI UI и ролевой моделью (User, Manager, SystemCleanup).

    • ML Inference Worker (Python, ONNX Runtime): классифицирует входящий текст (Task, Idea, Spam) с динамическим батчированием запросов (BatchingClassifierService) для максимальной утилизации CPU.

    • OrderService (.NET 10, MassTransit, RabbitMQ): сервис создания и обработки заказов, изолированный от сбоев приёма.

* Ключевые инженерные решения

    • Аутентификация и ролевая авторизация (Keycloak + OIDC / RBAC):

	    • Вход через OpenID Connect (Authorization Code + PKCE) с автоматическим импортом конфигурации Keycloak при старте docker compose и поддержкой интерактивной авторизации прямо в Scalar UI.
	
        • Гранулярные политики доступа по ролям:
		
            • Анонимный доступ (GET /intake/{id}): возвращает урезанную публичную проекцию статуса заявки без внутренних метаданных (category, confidence, error).
		
            • User / Manager: полный доступ к деталям заявки; роль Manager дополнительно открывает очередь ручной модерации (GET /intake) и ручной резолвинг (POST /intake/{id}/resolve).
		
            • SystemCleanup: доступ к административной очистке просроченных ключей идемпотентности (DELETE /admin/idempotency/expired).

    • Двухуровневая идемпотентность (Idempotency-Key):

	    • Внешний уровень (Client -> GatewayService): поддержка HTTP-заголовка Idempotency-Key (включая детерминированные ключи {key}:{index} для батчей) с частичным уникальным индексом в PostgreSQL (SqlState 23505) и защитой от параллельных гонок (race conditions).

	    • Внутренний уровень (Outbox -> OrderService): передача UUIDv7 ключа заявки при ретраях фонового воркера исключает создание дублей заказов.

    • Transactional Outbox: гарантирует, что ни одна принятая заявка не потеряется при временной недоступности ML-сервиса или OrderService.

    • Отказоустойчивость (Polly): настроены политики экспоненциальных повторов (Retry with Jitter), таймаутов и размыкания цепи (Circuit Breaker) для межсервисных вызовов.

    • Сквозная трассировка (OpenTelemetry + Seq): прокидывание TraceId через HTTP-заголовки, таблицу Outbox и сообщения брокера позволяет отследить полный жизненный цикл каждой заявки в едином дашборде.
    
    • Событийная синхронизация статусов (RabbitMQ + MassTransit): после обработки заказа `OrderService` публикует событие `OrderStatusChangedEvent` в брокер, а `GatewayService` идемпотентно обновляет статус исходной заявки, обеспечивая итоговую согласованность (*eventual consistency*) между сервисами.


* Производительность и тестирование и CI

    • Интеграционные тесты (xUnit + Testcontainers): полный прогон сценариев на реальных контейнерах PostgreSQL и RabbitMQ, включая тесты конкурентной отправки дубликатов (Task.WhenAll).

    • Матрица интеграционных тестов безопасности (401 Unauthorized, 403 Forbidden, 200 OK / 202 Accepted и проверка сериализуемых полей DTO) для всех ролей (Anonymous, User, Manager, SystemCleanup) через кастомный TestAuthHandler.

    • CI/CD (GitHub Actions): автоматическая сборка решения и прогон всех юнит- и интеграционных тестов в контейнерах на каждый `push` и `pull_request`.
    
    • Нагрузочное тестирование (NBomber):
	
    • Оптимизация конвейера (динамический батчинг ML + пулинг соединений + индексы БД) позволила достичь стабильной пропускной способности ~140 RPS при p95 latency < 160 мс на CPU без деградации и потерь сообщений.

Быстрый запуск (Docker Compose)

1. Клонируйте репозиторий:
```bash
git clone https://github.com/AntonAlekseevAA/WebApplication3.git
cd WebApplication3
```
2. Запустите всю инфраструктуру одной командой:
```bash
docker compose up -d --build
```

3. Доступные эндпоинты после запуска:

   * **GatewayService Scalar UI (с авторизацией через Keycloak):** `http://localhost:5000/scalar/v1`
   * **GatewayService API & OpenAPI JSON:** `http://localhost:5000/openapi/v1.json`
   * **Keycloak Admin Console:** `http://localhost:8080`
   * **Seq (логи и распределённые трассировки):** `http://localhost:5341`
   * **RabbitMQ Management UI:** `http://localhost:15672`
