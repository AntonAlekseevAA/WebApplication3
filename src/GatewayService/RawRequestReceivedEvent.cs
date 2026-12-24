namespace GatewayService
{
    public record RawRequestReceivedEvent(Guid IntakeRequestId, string Text);
}