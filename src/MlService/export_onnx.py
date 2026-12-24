from optimum.onnxruntime import ORTModelForSequenceClassification
from transformers import AutoTokenizer

MODEL_PATH = "./my_model/"
ONNX_PATH = "./my_model_onnx"

print(f"[INFO] Конвертация модели из {MODEL_PATH} в формат ONNX...")

ort_model = ORTModelForSequenceClassification.from_pretrained(MODEL_PATH, export=True)
tokenizer = AutoTokenizer.from_pretrained(MODEL_PATH)

ort_model.save_pretrained(ONNX_PATH)
tokenizer.save_pretrained(ONNX_PATH)

print(f"[INFO] Готово! Модель сохранена в {ONNX_PATH}")