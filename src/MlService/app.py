import csv
import datetime
import os
import threading
import urllib.request
from contextlib import asynccontextmanager
from pathlib import Path
from typing import List, Dict

import numpy as np
# from transformers import AutoTokenizer
import onnxruntime as ort
from fastapi import FastAPI, HTTPException, BackgroundTasks
from pydantic import BaseModel, Field
from tokenizers import Tokenizer

# --- Конфигурация ---
TOKENIZER_DIR = "./my_model_onnx"
CONFIDENCE_THRESHOLD = 0.80
MAX_LENGTH = 128  # Для коротких фраз этого с запасом, ускорит инференс
UNCERTAIN_LOG_PATH = "./uncertain_cases.csv"

ID2LABEL = {
    0: "Задача",
    1: "Идея",
    2: "Спам/Шум"
}

# Глобальный словарь для хранения загруженных артефактов
ml_models = {}
csv_lock = threading.Lock()

def softmax(logits: np.ndarray) -> np.ndarray:
    exp_logits = np.exp(logits - np.max(logits, axis=-1, keepdims=True))
    return exp_logits / np.sum(exp_logits, axis=-1, keepdims=True)

def log_uncertain_predictions(predictions: List["PredictResponse"]):
    uncertain_items = [p for p in predictions if not p.is_confident]
    if not uncertain_items:
        return

    with csv_lock:
        file_exists = os.path.isfile(UNCERTAIN_LOG_PATH)
        with open(UNCERTAIN_LOG_PATH, mode="a", newline="", encoding="utf-8-sig") as f:
            writer = csv.writer(f, delimiter=";")

            if not file_exists:
                writer.writerow([
                    "timestamp",
                    "text",
                    "suggested_label",
                    "confidence",
                    "prob_task",
                    "prob_idea",
                    "prob_spam",
                    "manual_label"
                ])

            now = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
            for item in uncertain_items:
                best_guess = max(item.probabilities, key=item.probabilities.get)
                writer.writerow([
                    now,
                    item.text,
                    best_guess,
                    item.confidence,
                    item.probabilities["Задача"],
                    item.probabilities["Идея"],
                    item.probabilities["Спам/Шум"],
                    ""
                ])

# --- Жизненный цикл приложения (Lifespan) ---
@asynccontextmanager
async def lifespan(app: FastAPI):
    print(f"[INFO] Загрузка Tokenizer из {TOKENIZER_DIR}")

    # 2. Загружаем токенизатор и модель один раз при старте
    tokenizer = Tokenizer.from_file(TOKENIZER_DIR + "/tokenizer.json")
    tokenizer.enable_truncation(max_length=128)
    tokenizer.enable_padding(length=128, pad_id=0, pad_type_id=0, pad_token="[PAD]", direction="right")

    MODEL_PATH = Path(os.getenv("MODEL_PATH", "model.onnx"))
    MODEL_URL = os.getenv(
        "MODEL_URL",
        "https://github.com/AntonAlekseevAA/WebApplication3/releases/download/v1.0-model/model.onnx"
    )

    def ensure_model_exists() -> None:
        if MODEL_PATH.exists():
            return
        print(f"Downloading ONNX model from {MODEL_URL}...")
        MODEL_PATH.parent.mkdir(parents=True, exist_ok=True)
        urllib.request.urlretrieve(MODEL_URL, MODEL_PATH)
        print(f"Model saved to {MODEL_PATH} ({MODEL_PATH.stat().st_size / 1024 / 1024:.1f} MB)")

    ensure_model_exists()
    session = ort.InferenceSession(
        str(Path(MODEL_PATH)),
        providers=["CPUExecutionProvider"]
    )
    ml_models["session"] = session

    ml_models["tokenizer"] = tokenizer
    # ml_models["model"] = model
    print("[INFO] Модель успешно загружена и готова к работе.")

    yield  # Здесь приложение работает и принимает запросы

    # Очистка ресурсов при остановке сервера
    ml_models.clear()
    print("[INFO] Ресурсы очищены.")


app = FastAPI(title="Text Classifier API (ONNX)", lifespan=lifespan)


# --- Pydantic-схемы (Валидация входа и выхода) ---
class PredictRequest(BaseModel):
    text: str = Field(..., min_length=1, description="Текст для классификации")


class BatchPredictRequest(BaseModel):
    texts: List[str] = Field(..., min_length=1, max_length=100, description="Список текстов")


class PredictResponse(BaseModel):
    text: str
    label_id: int
    label_name: str
    is_confident: bool
    confidence: float
    probabilities: Dict[str, float]

def tokenize(texts: list[str]) -> dict[str, list]:
    tokenizer = ml_models["tokenizer"]
    encodings = tokenizer.encode_batch(texts)
    return {
        "input_ids": [e.ids for e in encodings],
        "attention_mask": [e.attention_mask for e in encodings],
        "token_type_ids": [e.type_ids for e in encodings],
    }

# --- Ядро инференса (Единая функция для 1 текста и для батча) ---
def run_inference(texts: List[str]) -> List[PredictResponse]:
    # model = ml_models["model"]
    session = ml_models["session"]

    tokenized = tokenize(texts)
    onnx_input = {
        "input_ids": np.array(tokenized["input_ids"], dtype=np.int64),
        "attention_mask": np.array(tokenized["attention_mask"], dtype=np.int64),
        "token_type_ids": np.array(tokenized["token_type_ids"], dtype=np.int64),
    }
    outputs = session.run(None, onnx_input)
    logits = outputs[0]
    probs = softmax(logits)

    results = []
    for text, prob_row in zip(texts, probs.tolist()):
        # Находим индекс класса с максимальной вероятностью
        max_prob = max(prob_row)
        pred_id = prob_row.index(max_prob)

        # Проверяем порог уверенности
        is_confident = max_prob >= CONFIDENCE_THRESHOLD
        if is_confident:
            label_id = pred_id
            label_name = ID2LABEL[pred_id]
        else:
            label_id = -1
            label_name = "Неопределенно / Требует проверки"

        # Формируем читаемый словарь вероятностей
        prob_dict = {
            ID2LABEL[i]: round(prob_row[i], 4) for i in range(len(ID2LABEL))
        }

        results.append(
            PredictResponse(
                text=text,
                label_id=label_id,
                label_name=label_name,
                is_confident=is_confident,
                confidence=round(max_prob, 4),
                probabilities=prob_dict
            )
        )

    return results


# --- Эндпоинты ---
@app.post("/predict", response_model=PredictResponse)
def predict_single(request: PredictRequest, background_tasks: BackgroundTasks) -> PredictResponse:
    if "session" not in ml_models:
        raise HTTPException(status_code=503, detail="Модель еще не загружена")
    # Оборачиваем 1 строку в список и берем нулевой элемент ответа
    results = run_inference([request.text])

    background_tasks.add_task(log_uncertain_predictions, results)
    return results[0]


@app.post("/predict_batch", response_model=List[PredictResponse])
def predict_batch(request: BatchPredictRequest, background_tasks: BackgroundTasks) -> List[PredictResponse]:
    if "session" not in ml_models:
        raise HTTPException(status_code=503, detail="Модель еще не загружена")

    results = run_inference(request.texts)
    background_tasks.add_task(log_uncertain_predictions, results)
    return results