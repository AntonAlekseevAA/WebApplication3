using System;

namespace OrderService.Contracts
{
    public class OrderResponse
    {
        public Guid OrderId { get; set; }

        public OrderResponse(Guid orderId)
        {
            OrderId = orderId;
        }
    }
}