using System.Threading.Channels;

namespace WebApplication4
{
    public class BatchingClassifierService(IMlServiceApi mlServiceApi, ILogger<BatchingClassifierService> logger) : BackgroundService
    {
        private readonly Channel<BatchItem> _channel = Channel.CreateBounded<BatchItem>(
            new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.Wait });

        private const int MaxBatchSize = 32;
        private static readonly TimeSpan MaxWaitTime = TimeSpan.FromMilliseconds(50);

        public async Task<ClassificationResult> ClassifyAsync(string text, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<ClassificationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _channel.Writer.WriteAsync(new BatchItem(text, tcs), ct);
            return await tcs.Task.WaitAsync(ct);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var batch = new List<BatchItem>(MaxBatchSize);

            while (!stoppingToken.IsCancellationRequested)
            {
                batch.Clear();

                if (!await _channel.Reader.WaitToReadAsync(stoppingToken))
                    break;

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeoutCts.CancelAfter(MaxWaitTime);

                try
                {
                    try
                    {
                        while (batch.Count < MaxBatchSize)
                        {
                            // Быстро выгребаем всё, что уже есть в канале без лишних await
                            while (batch.Count < MaxBatchSize && _channel.Reader.TryRead(out var item))
                            {
                                batch.Add(item);
                            }

                            // Если набрали полную пачку (32 шт.) — сразу выходим и шлём в Python, не ждём остаток 50 мс
                            if (batch.Count >= MaxBatchSize)
                                break;

                            // Если пачка неполная — ждём новые элементы, пока не сработает таймер 50 мс
                            if (!await _channel.Reader.WaitToReadAsync(timeoutCts.Token))
                                break;
                        }
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Таймер 50 мс истёк — это НЕ ошибка, просто закрываем сбор батча и идём отправлять то, что набралось
                    }

                    var texts = batch.Select(x => x.Text).ToList();

                    if (batch.Count == 0)
                        continue;

                    var response = await mlServiceApi.PredictBatchAsync(new PythonBatchRequest(texts), stoppingToken);

                    for (int i = 0; i < batch.Count; i++)
                    {
                        batch[i].Tcs.TrySetResult(response[i]);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Ошибка при обработке батча из {Count} элементов", batch.Count);
                    foreach (var item in batch)
                    {
                        item.Tcs.TrySetException(ex);
                    }
                }
            }
        }
    }
}