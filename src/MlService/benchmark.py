import asyncio
import statistics
import time
import httpx

URL_SINGLE = "http://localhost:8080/predict"  # Поправь под свои пути
URL_BATCH = "http://localhost:8080/predict_batch"  # Поправь под свои пути

TOTAL_REQUESTS = 500
CONCURRENCY = 20
BATCH_SIZE = 32

SAMPLE_TEXTS = [
    "Купить молоко и хлеб после работы",
    "А что если сделать интеграцию с календарем через вебхуки?",
    "Вы выиграли айфон, перейдите по ссылке срочно!",
    "Неуверенный текст абракадабра 12345",
    "Что если Валиру подергать за хвост?"
]


async def worker(client: httpx.AsyncClient, sem: asyncio.Semaphore, url: str, payload: dict, latencies: list):
    async with sem:
        start = time.perf_counter()
        resp = await client.post(url, json=payload)
        resp.raise_for_status()
        latencies.append((time.perf_counter() - start) * 1000)  # в мс


async def run_benchmark(name: str, url: str, payload: dict, items_per_req: int):
    sem = asyncio.Semaphore(CONCURRENCY)
    latencies = []

    async with httpx.AsyncClient(timeout=30.0) as client:
        # Прогрев (warm-up) ONNX сессии
        for _ in range(5):
            await client.post(url, json=payload)

        start_total = time.perf_counter()
        tasks = [worker(client, sem, url, payload, latencies) for _ in range(TOTAL_REQUESTS)]
        await asyncio.gather(*tasks)
        total_time = time.perf_counter() - start_total

    latencies.sort()
    rps = TOTAL_REQUESTS / total_time
    throughput = (TOTAL_REQUESTS * items_per_req) / total_time
    p50 = statistics.median(latencies)
    p95 = latencies[int(len(latencies) * 0.95)]
    p99 = latencies[int(len(latencies) * 0.99)]

    print(f"--- {name} ---")
    print(f"Всего запросов: {TOTAL_REQUESTS} (конкурентность: {CONCURRENCY})")
    print(f"RPS (запросов/сек): {rps:.1f}")
    print(f"Throughput (строк/сек): {throughput:.1f}")
    print(f"Latency: p50={p50:.2f} мс | p95={p95:.2f} мс | p99={p99:.2f} мс\n")


async def main():
    # Тест 1: Одиночные строки (поправь ключ "text" под свою Pydantic-схему)
    await run_benchmark(
        "Single Endpoint",
        URL_SINGLE,
        {"text": SAMPLE_TEXTS[0]},
        items_per_req=1
    )

    # Тест 2: Батчи (поправь ключ "texts" под свою Pydantic-схему)
    batch_payload = {"texts": (SAMPLE_TEXTS * (BATCH_SIZE // len(SAMPLE_TEXTS) + 1))[:BATCH_SIZE]}
    await run_benchmark(
        f"Batch Endpoint (size={BATCH_SIZE})",
        URL_BATCH,
        batch_payload,
        items_per_req=BATCH_SIZE
    )


if __name__ == "__main__":
    asyncio.run(main())