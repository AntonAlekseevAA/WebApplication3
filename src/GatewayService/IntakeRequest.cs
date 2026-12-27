namespace GatewayService
{
    public class IntakeRequest
    {
        public Guid Id { get; init; } // Будет служить IdempotencyKey при походе в OrderService!
        public string Text { get; init; } = string.Empty;
        public IntakeStatus Status { get; private set; }
        public string? Category { get; private set; }
        public double? Confidence { get; private set; }
        public Guid? OrderId { get; private set; }
        public string? Error { get; private set; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime? ProcessedAtUtc { get; private set; }

        public string? IdempotencyKey { get; private set; }

        private IntakeRequest() { }

        public IntakeRequest(Guid id, string text, DateTime createdAtUtc, string? clientIdempotencyKey = null)
        {
            Id = id;
            Text = text;
            Status = IntakeStatus.PendingClassification;
            CreatedAtUtc = createdAtUtc;
            IdempotencyKey = clientIdempotencyKey;
        }

        public void MarkAsCreated(string category, double confidence, Guid orderId)
        {
            Status = IntakeStatus.Created;
            Category = category;
            Confidence = confidence;
            OrderId = orderId;
            Error = null;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void MarkAsRejectedAsSpam(string category, double confidence)
        {
            Status = IntakeStatus.RejectedAsSpam;
            Category = category;
            Confidence = confidence;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void MarkAsManualReview(string category, double confidence)
        {
            Status = IntakeStatus.ManualReview;
            Category = category;
            Confidence = confidence;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void MarkAsFailed(string error)
        {
            Status = IntakeStatus.Failed;
            Error = error;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void ApproveManually(string category)
        {
            Status = IntakeStatus.PendingClassification;
            Category = category;
            Confidence = 1.0;
        }

        public void RejectManually()
        {
            Status = IntakeStatus.RejectedAsSpam;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void MarkOrderCompleted(Guid orderId)
        {
            OrderId = orderId;
            Status = IntakeStatus.Completed;
            ProcessedAtUtc = DateTime.UtcNow;
        }

        public void MarkOrderFailed(string reason)
        {
            Error = reason;
        }
    }
}