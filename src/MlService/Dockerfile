# Базовый облегченный образ Python
FROM python:3.12-slim

# Переменные окружения:
# 1. Запрещаем Python создавать .pyc файлы
# 2. Выводим print() и логи Uvicorn сразу в консоль без буферизации
ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1

# Рабочая директория внутри контейнера
WORKDIR /app

# Сначала копируем только requirements.txt, чтобы закэшировать слой установки библиотек
COPY requirements2.txt requirements.txt
RUN pip install --no-cache-dir -r requirements.txt

# Копируем код приложения и сконвертированную ONNX-модель
COPY app.py .
COPY my_model_onnx/ ./my_model_onnx/

# Создаем папку для логов неуверенных предсказаний
RUN mkdir -p /app/logs

# Открываем порт 8080 (помня про конфликт с IncrediBuild на 8000 в Windows)
EXPOSE 8080

# Важно: внутри контейнера слушаем 0.0.0.0, а не 127.0.0.1,
# иначе запросы снаружи контейнера не пройдут!
CMD ["uvicorn", "app:app", "--host", "0.0.0.0", "--port", "8080", "--workers", "1"]