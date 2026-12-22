import torch
from transformers import AutoTokenizer, AutoModelForSequenceClassification

# Загружаем вашу обученную модель с диска
model_path = "./my_model"
tokenizer = AutoTokenizer.from_pretrained(model_path)
model = AutoModelForSequenceClassification.from_pretrained(model_path)
model.eval()  # переводим в режим предсказания (отключаем обучение)

labels_map = {0: "Задача", 1: "Идея", 2: "Шум"}  # подставьте ваши названия классов


def classify(text):
    inputs = tokenizer(text, return_tensors="pt", truncation=True, max_length=128)
    with torch.no_grad():
        logits = model(**inputs).logits

    # Переводим сырые оценки в вероятности (от 0 до 1)
    probs = torch.softmax(logits, dim=-1)[0]
    pred_id = probs.argmax().item()
    confidence = probs[pred_id].item()

    return labels_map[pred_id], confidence


# Тестируем на своих фразах
while True:
    user_text = input("\nВведите фразу (или 'exit'): ")
    if user_text.lower() == "exit":
        break
    category, conf = classify(user_text)
    print(f"Категория: {category} | Уверенность: {conf:.1%}")