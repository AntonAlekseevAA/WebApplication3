import torch
from transformers import AutoTokenizer, AutoModelForSequenceClassification

# Загружаем вашу уже обученную модель из папки ./my_model
model_path = "./my_model"
tokenizer = AutoTokenizer.from_pretrained(model_path)
model = AutoModelForSequenceClassification.from_pretrained(model_path)

text = "Исправить ошибку при установке и получить промокод на курс по Python"
true_label = torch.tensor([2])  # Говорим модели: правильный ответ — класс 2 (Спам)

# --- ЧАСТЬ 1: Токенизация (Текст -> Числа -> Тензор) ---
inputs = tokenizer(text, return_tensors="pt")
token_ids = inputs["input_ids"][0]
tokens = tokenizer.convert_ids_to_tokens(token_ids)

print("=== 1. ТОКЕНИЗАЦИЯ ===")
print("Размер тензора input_ids:", inputs["input_ids"].shape)
for tid, tok in zip(token_ids.tolist(), tokens):
    print(f"ID: {tid:<6} | Токен: {tok}")

# --- ЧАСТЬ 2: Смотрим на реальные веса ДО шага обучения ---
# Берем последний линейный слой (голову классификатора: матрица 3x312)
# Посмотрим на первые 5 весов для класса 2 (Спам)
weights_before = model.classifier.weight[2, :5].detach().clone()
print("\n=== 2. ВЕСА КЛАССА 'СПАМ' ДО ШАГА (первые 5 из 312) ===")
print(weights_before)

# --- ЧАСТЬ 3: Один ручной шаг градиентного спуска ---
optimizer = torch.optim.SGD(model.parameters(), lr=0.01)  # Простой спуск без инерции для наглядности

# 1. Прямой проход (Forward pass)
outputs = model(**inputs, labels=true_label)
loss = outputs.loss
probs_before = torch.softmax(outputs.logits, dim=-1)[0]

print(f"\nОшибка (Loss) до шага: {loss.item():.4f}")
print(f"Вероятности до шага: {[round(p, 4) for p in probs_before.tolist()]}")

# 2. Обратный проход (Backpropagation) — считаем градиенты
loss.backward()
grads = model.classifier.weight.grad[2, :5].detach().clone()
print("\n=== 3. ГРАДИЕНТЫ (направление уклона для этих 5 весов) ===")
print(grads)

# 3. Шаг оптимизатора: W_новый = W_старый - lr * grad
optimizer.step()
weights_after = model.classifier.weight[2, :5].detach().clone()

print("\n=== 4. ВЕСА ПОСЛЕ ШАГА ===")
print(weights_after)

# Проверяем, как изменилось предсказание на этой же фразе после 1 шага
with torch.no_grad():
    new_logits = model(**inputs).logits
    probs_after = torch.softmax(new_logits, dim=-1)[0]

print(f"\nВероятности ПОСЛЕ 1 шага: {[round(p, 4) for p in probs_after.tolist()]}")

import torch.nn.functional as F

def get_sentence_vector(sentence):
    inp = tokenizer(sentence, return_tensors="pt")
    with torch.no_grad():
        # Достаем вектор [CLS] (312 чисел) до финального слоя классификации
        hidden = model.bert(**inp).last_hidden_state
        return hidden[:, 0, :]

v_trick = get_sentence_vector("Исправить ошибку при установке и получить промокод на курс по Python")
v_task  = get_sentence_vector("Исправить ошибку при установке пакета в Python")
v_spam  = get_sentence_vector("Получи бесплатный промокод на курс со скидкой 50%")

# Считаем косинусное сходство (от -1 до 1)
sim_to_task = F.cosine_similarity(v_trick, v_task).item()
sim_to_spam = F.cosine_similarity(v_trick, v_spam).item()

print(f"Сходство обманки с Задачей: {sim_to_task:.4f}")
print(f"Сходство обманки со Спамом: {sim_to_spam:.4f}")