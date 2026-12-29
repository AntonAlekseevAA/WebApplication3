using GatewayService.Serialization;

namespace GatewayService
{
    public sealed record IntakeStatusResponse(
    Guid Id,
    string Status,
    [property: ProtectedIntakeField] string? Category,
    [property: ProtectedIntakeField] double? Confidence,
    Guid? OrderId,
    [property: ProtectedIntakeField] string? Error);
}