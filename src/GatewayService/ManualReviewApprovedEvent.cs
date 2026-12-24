namespace GatewayService
{
    public record ManualReviewApprovedEvent(Guid IntakeRequestId, string Text, string Category);
}