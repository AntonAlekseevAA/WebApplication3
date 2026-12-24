import pandas as pd
import torch
from datasets import Dataset
from sklearn.metrics import accuracy_score
from sklearn.model_selection import train_test_split

import os
os.environ["HF_HUB_OFFLINE"] = "1"
os.environ["TRANSFORMERS_OFFLINE"] = "1"

from transformers import (
    AutoTokenizer,
    AutoModelForSequenceClassification,
    TrainingArguments,
    Trainer
)

# 1. Загрузка и разбиение вашего датасета
# df = pd.read_csv("data.csv", sep=";")  # поправьте sep, если разделитель запятая
# df = pd.read_csv("train.csv", sep=";")  # поправьте sep, если разделитель запятая

# train_df, test_df = train_test_split(
 #   df, test_size=0.2, random_state=42, stratify=df["label"]
# )

train_df = pd.read_csv("train.csv", sep=";")
test_df = pd.read_csv("test.csv", sep=";")

num_labels = train_df["label"].nunique()

train_ds = Dataset.from_pandas(train_df.reset_index(drop=True))
test_ds = Dataset.from_pandas(test_df.reset_index(drop=True))

# 2. Загрузка токенизатора и предобученной модели
model_name = "cointegrated/rubert-tiny2"
tokenizer = AutoTokenizer.from_pretrained(model_name, local_files_only=True)
model = AutoModelForSequenceClassification.from_pretrained(
    model_name, num_labels=num_labels, local_files_only=True
)

# Функция перевода текста в токены
def tokenize(batch):
    return tokenizer(batch["text"], padding="max_length", truncation=True, max_length=128)

train_ds = train_ds.map(tokenize, batched=True)
test_ds = test_ds.map(tokenize, batched=True)

# 3. Метрика для оценки на экзамене
def compute_metrics(eval_pred):
    logits, labels = eval_pred
    predictions = logits.argmax(axis=-1)
    return {"accuracy": accuracy_score(labels, predictions)}

# 4. Настройка и запуск обучения
training_args = TrainingArguments(
    output_dir="./results",
    num_train_epochs=15,              # сколько раз модель пройдет по всему датасету
    per_device_train_batch_size=8,
    eval_strategy="epoch",           # проверять точность после каждой эпохи
    save_strategy="no",
    logging_steps=5,
    learning_rate=5e-5
)

trainer = Trainer(
    model=model,
    args=training_args,
    train_dataset=train_ds,
    eval_dataset=test_ds,
    compute_metrics=compute_metrics,
)

trainer.train()

# 5. Сохранение готовой модели
model.save_pretrained("./my_model")
tokenizer.save_pretrained("./my_model")
print("Обучение завершено, модель сохранена в папку ./my_model")