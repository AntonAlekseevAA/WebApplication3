namespace GatewayService
{
    public record IntakeItemResult(
    string Text,
    string Status,      // "Created" | "Ignored" | "ManualReview" | "Failed"
    string? Category,
    double Confidence,
    Guid? OrderId,
    string? Error = null);
}