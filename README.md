# AI-Driven Intake & Order Processing Platform (.NET + Python ONNX)

Асинхронная микросервисная система приёма, ML-классификации и маршрутизации пользовательских обращений с гарантированной доставкой, динамическим батчингом и сквозной идемпотентностью.

## Архитектура

```mermaid
flowchart LR
    Client([Клиент / Оператор]) -->|POST /api/intake| GW[GatewayService<br/>.NET / Minimal APIs]
    GW -->|1. ACID Tx:<br/>IntakeRequest + Outbox| GW_DB[(PostgreSQL<br/>gateway_db)]
    GW -->|202 Accepted| Client

    Worker[IntakeOutboxProcessorJob<br/>SKIP LOCKED + Batching] -->|2. Poll batch 32| GW_DB
    Worker -->|3. Dynamic Batch<br/>Channel| ML[MlService<br/>Python FastAPI + ONNX]
    ML -->|Category + Confidence| Worker

    Worker -->|4a. Confidence >= 0.8<br/>Task / Idea| ORD[OrderService<br/>.NET + Idempotency]
    Worker -->|4b. Confidence < 0.8| GW_DB
    ORD -->|2-Phase Idempotency<br/>+ Outbox| ORD_DB[(PostgreSQL<br/>order_db)]

    Client -->|POST /intake/id/resolve| GW
