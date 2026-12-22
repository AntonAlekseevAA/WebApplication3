namespace GatewayService
{
    public interface IIntakeService
    {
        Task<IntakeItemResult> ProcessApprovedAsync(Guid idempotencyKey, string text, string category, CancellationToken ct);
        Task<IntakeItemResult> ProcessSingleAsync(Guid idempotencyKey, string text, CancellationToken ct);
    }
}