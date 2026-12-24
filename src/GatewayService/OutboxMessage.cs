namespace GatewayService
{
    public class OutboxMessage
    {
        public Guid Id { get; init; }
        public string Type { get; init; } = string.Empty;
        public string Payload { get; init; } = string.Empty;
        public DateTime CreatedAtUtc { get; init; }
        public DateTime? ProcessedAtUtc { get; private set; }
        public string? Error { get; private set; }

        public string? TraceId { get; private set; }

        public Guid IdempotencyKey { get; private set; }

        public int RetryCount { get; private set; }

        private OutboxMessage() { } // Для EF Core

        public OutboxMessage(Guid id, string type, string payload, DateTime createdAtUtc, string traceId, Guid idempotencyKey)
        {
            Id = id;
            Type = type;
            Payload = payload;
            CreatedAtUtc = createdAtUtc;
            TraceId = traceId;
            IdempotencyKey = idempotencyKey;
        }

        public void MarkAsProcessed(DateTime processedAtUtc)
        {
            ProcessedAtUtc = processedAtUtc;
            Error = null;
        }

        public void MarkAsFailed(string error, DateTime utcNow, int maxRetries = 5)
        {
            Error = error;
            RetryCount++;

            if (RetryCount >= maxRetries)
            {
                ProcessedAtUtc = utcNow; // Прекращаем бесконечные ретраи (Dead Letter)
            }
        }
    }
}