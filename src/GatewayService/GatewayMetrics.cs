using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace GatewayService;

public sealed class GatewayMetrics
{
    public const string MeterName = "GatewayService.Intake";

    private readonly Counter<long> _processedRequests;
    private readonly Counter<long> _manualReviewsResolved;
    private readonly Histogram<double> _outboxBatchDurationMs;
    private readonly Histogram<int> _outboxBatchSize;

    public GatewayMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);

        _processedRequests = meter.CreateCounter<long>(
            name: "intake.requests.processed",
            unit: "{request}",
            description: "Количество обработанных заявок в разрезе финального статуса");

        _manualReviewsResolved = meter.CreateCounter<long>(
            name: "intake.manual_review.resolved",
            unit: "{request}",
            description: "Решения операторов по заявкам ManualReview");

        _outboxBatchDurationMs = meter.CreateHistogram<double>(
            name: "intake.outbox.batch.duration",
            unit: "ms",
            description: "Длительность обработки одного батча Outbox");

        _outboxBatchSize = meter.CreateHistogram<int>(
            name: "intake.outbox.batch.size",
            unit: "{message}",
            description: "Размер батча, вычитанного воркером Outbox");
    }

    public void RecordProcessed(string status, string? category = null)
    {
        _processedRequests.Add(1, new TagList
        {
            { "status", status },
            { "category", category ?? "unknown" }
        });
    }

    public void RecordManualReviewResolved(bool approved)
    {
        _manualReviewsResolved.Add(1, new TagList
        {
            { "decision", approved ? "approved" : "rejected" }
        });
    }

    public void RecordOutboxBatch(int batchSize, double durationMs)
    {
        _outboxBatchSize.Record(batchSize);
        _outboxBatchDurationMs.Record(durationMs);
    }
}