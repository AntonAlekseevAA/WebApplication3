using System;

namespace OrderService.Contracts
{
    public class OrderStatusChangedEvent
    {
        public OrderStatusChangedEvent(Guid eventId, Guid orderId, Guid intakeId, string status, string reason, DateTime occurredAtUtc)
        {
            EventId = eventId;
            OrderId = orderId;
            IntakeId = intakeId;
            Status = status;
            Reason = reason;
            OccurredAtUtc = occurredAtUtc;
        }

        public Guid EventId { get; private set; }
        public Guid OrderId { get; private set; }
        public Guid IntakeId { get; private set; }
        public string Status { get; private set; }
        public string Reason {  get; private set; }
        public DateTime OccurredAtUtc { get; private set; }
    }
}