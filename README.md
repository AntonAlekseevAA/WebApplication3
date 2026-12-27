AI Intake & Order Routing Platform (.NET 10 + ONNX)





Микросервисная платформа для приёма, ML-классификации и отказоустойчивой маршрутизации входящих заявок. Проект спроектирован с фокусом на гарантию доставки сообщений, двухуровневую идемпотентность, сквозную наблюдаемость и предсказуемую производительность под нагрузкой.

Архитектура системы


```mermaid
flowchart LR
    Client([Client / API]) -->|POST /classify + Idempotency-Key| GW[GatewayService .NET 10]
    GW -->|1. Atomic Save| PG1[(PostgreSQL Gateway)]
    PG1 -->|2. Transactional Outbox| Worker[Outbox Background Worker]
    Worker -->|3. Dynamic Batching gRPC/HTTP| ML[Python ML Service ONNX]
    Worker -->|4. Polly Retry + Circuit Breaker| OS[OrderService .NET 10]
    OS -->|Atomic Save| PG2[(PostgreSQL Orders)]
    OS <-->|Async Events| RMQ[[RabbitMQ / MassTransit]]
    GW -.->|Traces & Logs| OTEL[OpenTelemetry + Seq]
    OS -.->|Traces & Logs| OTEL

```


* Основные компоненты:

    • GatewayService (.NET 10, Minimal API, EF Core): точка входа для одиночных (/classify) и пакетных (/classify/batch) заявок. Обеспечивает атомарное сохранение в PostgreSQL и фоновую обработку через паттерн Transactional Outbox.

    • ML Inference Worker (Python, ONNX Runtime): классифицирует входящий текст (Task, Idea, Spam) с динамическим батчированием запросов (BatchingClassifierService) для максимальной утилизации CPU.

    • OrderService (.NET 10, MassTransit, RabbitMQ): сервис создания и обработки заказов, изолированный от сбоев приёма.

* Ключевые инженерные решения

    • Двухуровневая идемпотентность (Idempotency-Key):

	• Внешний уровень (Client -> GatewayService): поддержка HTTP-заголовка Idempotency-Key (включая детерминированные ключи {key}:{index} для батчей) с частичным уникальным индексом в PostgreSQL (SqlState 23505) и защитой от параллельных гонок (race conditions).

	• Внутренний уровень (Outbox -> OrderService): передача UUIDv7 ключа заявки при ретраях фонового воркера исключает создание дублей заказов.

    • Transactional Outbox: гарантирует, что ни одна принятая заявка не потеряется при временной недоступности ML-сервиса или OrderService.

    • Отказоустойчивость (Polly): настроены политики экспоненциальных повторов (Retry with Jitter), таймаутов и размыкания цепи (Circuit Breaker) для межсервисных вызовов.

    • Сквозная трассировка (OpenTelemetry + Seq): прокидывание TraceId через HTTP-заголовки, таблицу Outbox и сообщения брокера позволяет отследить полный жизненный цикл каждой заявки в едином дашборде.
    
    • Событийная синхронизация статусов (RabbitMQ + MassTransit): после обработки заказа `OrderService` публикует событие `OrderStatusChangedEvent` в брокер, а `GatewayService` идемпотентно обновляет статус исходной заявки, обеспечивая итоговую согласованность (*eventual consistency*) между сервисами.


* Производительность и тестирование

    • Интеграционные тесты (xUnit + Testcontainers): полный прогон сценариев на реальных контейнерах PostgreSQL и RabbitMQ, включая тесты конкурентной отправки дубликатов (Task.WhenAll).
    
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

   * **GatewayService API & OpenAPI JSON:** `http://localhost:5000/openapi/v1.json`
   * **Seq (логи и распределённые трассировки):** `http://localhost:5341`
   * **RabbitMQ Management UI:** `http://localhost:15672`
