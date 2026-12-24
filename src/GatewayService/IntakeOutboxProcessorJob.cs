using GatewayService.Data;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Text.Json;

namespace GatewayService
{
    public sealed class IntakeOutboxProcessorJob(
        IServiceScopeFactory serviceScopeFactory,
        GatewayMetrics metrics,
        ILogger<IntakeOutboxProcessorJob> logger) : BackgroundService
    {
        private const int BatchSize = 32; // Ровно под размер батча ONNX!
        private static readonly TimeSpan PollingInterval = TimeSpan.FromMilliseconds(500);
        private static readonly ActivitySource _activitySource = new("GatewayOutboxWorker");

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            logger.LogInformation("IntakeOutboxProcessorJob запущен.");

            while (!stoppingToken.IsCancellationRequested)
            {
                var processedCount = 0;
                try
                {
                    processedCount = await ProcessBatchAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Критическая ошибка при обработке пачки Outbox в Gateway.");
                }
                
                if (processedCount < BatchSize)
                    await Task.Delay(PollingInterval, stoppingToken);
            }
        }

        private async Task<int> ProcessBatchAsync(CancellationToken ct)
        {
            await using var scope = serviceScopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
            var intakeService = scope.ServiceProvider.GetRequiredService<IIntakeService>();

            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);

            var sw = Stopwatch.StartNew();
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
                return 0;

            metrics.RecordOutboxBatch(messages.Count, sw.Elapsed.TotalMilliseconds);

            var workItems = messages.Select(m => m.Type switch
            {
                nameof(RawRequestReceivedEvent) =>
                    JsonSerializer.Deserialize<RawRequestReceivedEvent>(m.Payload) is { } raw
                        ? new WorkItem(m, raw.IntakeRequestId, raw.Text, ApprovedCategory: null)
                        : null,

                nameof(ManualReviewApprovedEvent) =>
                    JsonSerializer.Deserialize<ManualReviewApprovedEvent>(m.Payload) is { } approved
                        ? new WorkItem(m, approved.IntakeRequestId, approved.Text, approved.Category)
                        : null,

                _ => new WorkItem(m, IntakeRequestId: null, Text: null, ApprovedCategory: null)
            }).ToList();

            var intakeIds = workItems
                .Where(x => x is not null && x.IntakeRequestId is not null)
                .Select(x => x!.IntakeRequestId!.Value)
                .Distinct()
                .ToList();

            var intakeRequestsById = await dbContext.IntakeRequests
                .Where(x => intakeIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, ct);

            // 2. В Task.WhenAll выполняется ТОЛЬКО сетевая работа (без касания dbContext!)
            var results = await Task.WhenAll(workItems.Select(async item =>
            {
                if (item.IntakeRequestId is not { } intakeId || item.Text is null)
                    return (item.Message, IntakeRequestId: (Guid?)null, Result: (IntakeItemResult?)null, Error: "Invalid payload or unknown event type");

                // Activity.Current работает через AsyncLocal — каждая параллельная задача получит свой изолированный спан с нужным parentId!
                using var activity = _activitySource.StartActivity(
                    "ProcessIntakeOutbox",
                    ActivityKind.Internal,
                    parentId: item.Message.TraceId);

                try
                {
                    var res = item.ApprovedCategory is null
                        ? await intakeService.ProcessSingleAsync(intakeId, item.Text, ct)
                        : await intakeService.ProcessApprovedAsync(intakeId, item.Text, item.ApprovedCategory, ct);

                    return (item.Message, IntakeRequestId: (Guid?)intakeId, Result: (IntakeItemResult?)res, Error: (string?)null);

                }
                catch (Exception ex)
                {
                    activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                    return (item.Message, IntakeRequestId: (Guid?)intakeId, Result: (IntakeItemResult?)null, Error: ex.Message);
                }
            }));

            // 3. После завершения всех сетевых вызовов обновляем сущности в ОДНОМ потоке
            foreach (var entry in results)
            {
                if (entry.Error is not null || entry.Result is null)
                {
                    entry.Message.MarkAsFailed(entry.Error ?? "Unknown error", DateTime.UtcNow);

                    if (entry.Message.ProcessedAtUtc is not null &&
                        entry.IntakeRequestId is { } failedId &&
                        intakeRequestsById.TryGetValue(failedId, out var failedRequest))
                    {
                        failedRequest.MarkAsFailed(entry.Error ?? "Max retries exceeded");
                    }

                    continue;
                }

                if (entry.IntakeRequestId is { } id &&
                    intakeRequestsById.TryGetValue(id, out var intakeRequest))
                {
                    switch (entry.Result.Status)
                    {
                        case "Created" when entry.Result.OrderId is { } orderId:
                            intakeRequest.MarkAsCreated(entry.Result.Category!, entry.Result.Confidence, orderId);

                            metrics.RecordProcessed(intakeRequest.Status.ToString(), intakeRequest.Category);
                            break;
                        case "Ignored":
                            intakeRequest.MarkAsRejectedAsSpam(entry.Result.Category!, entry.Result.Confidence);

                            metrics.RecordProcessed(intakeRequest.Status.ToString(), intakeRequest.Category);
                            break;
                        case "ManualReview":
                            intakeRequest.MarkAsManualReview(entry.Result.Category!, entry.Result.Confidence);

                            metrics.RecordProcessed(intakeRequest.Status.ToString(), intakeRequest.Category);
                            break;
                        default:
                            intakeRequest.MarkAsFailed(entry.Result.Error ?? "OrderId is missing");

                            metrics.RecordProcessed(intakeRequest.Status.ToString(), intakeRequest.Category);
                            break;
                    }
                }

                entry.Message.MarkAsProcessed(DateTime.UtcNow);
            }

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return messages.Count;
        }

        private sealed record WorkItem(OutboxMessage Message, Guid? IntakeRequestId, string? Text, string? ApprovedCategory);
    }
}