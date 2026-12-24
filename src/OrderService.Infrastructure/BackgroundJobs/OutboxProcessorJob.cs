using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text.Json;

namespace OrderService.Infrastructure.BackgroundJobs
{
    public sealed class OutboxProcessorJob(IServiceScopeFactory serviceScopeFactory, ILogger<OutboxProcessorJob> logger) : BackgroundService
    {
        private const int BatchSize = 20;
        private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(2);

        private static readonly ActivitySource _activitySource = new("OutboxWorker");

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            logger.LogInformation("OutboxProcessorJob запущен.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessBatchAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Критическая ошибка при обработке пачки Outbox.");
                }

                await Task.Delay(PollingInterval, stoppingToken);
            }
        }

        private async Task ProcessBatchAsync(CancellationToken ct)
        {
            using var scope = serviceScopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var messageBus = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

            // Открываем явную транзакцию, чтобы удерживать блокировку строк (SKIP LOCKED) до коммита
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);

            // FOR UPDATE SKIP LOCKED позволяет безопасно запускать несколько инстансов воркера
            var messages = await dbContext.OutboxMessages
                .FromSqlRaw($"""
                SELECT * FROM "OutboxMessages"
                WHERE "ProcessedAtUtc" IS NULL
                ORDER BY "CreatedAtUtc"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
                .ToListAsync(ct);

            if (messages.Count == 0)
            {
                return;
            }

            foreach (var message in messages)
            {
                try
                {
                    // Отправляем в RabbitMQ (внутри должен быть включен Publisher Confirms)
                    var messageType = MessageTypeResolver.Resolve(message.Type);
                    if (messageType is null)
                    {
                        throw new InvalidOperationException($"Тип сообщения не найден {message.Type}");
                    }

                    var messageEvent = JsonSerializer.Deserialize(message.Payload, messageType);
                    if (messageEvent is null)
                    {
                        throw new InvalidOperationException("Не удалось десериализовать payload сообщения");
                    }

                    using (Serilog.Context.LogContext.PushProperty("TraceId", message.TraceId))
                    {
                        logger.LogInformation("Отправка сообщения {MessageId} в RabbitMQ", message.Id);
                        using var activity = _activitySource.StartActivity(
                            "ProcessOutboxMessage",
                            ActivityKind.Producer,
                            parentId: message.TraceId);
                        await messageBus.Publish(messageEvent, messageType, ctx =>
                        {
                            // ctx.MessageId = message.Id;
                            if (!string.IsNullOrWhiteSpace(message.TraceId))
                            {
                                ctx.Headers.Set("TraceId", message.TraceId);
                                ctx.Headers.Set("Idempotency-Key", message.IdempotencyKey);
                            }
                        },
                        ct);
                    }

                    logger.LogInformation("Сообщение {MessageId} отправлено в RabbitMQ", message.Id);

                    message.MarkAsProcessed(DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Не удалось отправить сообщение {MessageId}", message.Id);
                    message.MarkAsFailed(ex.Message);
                }
            }

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }
}