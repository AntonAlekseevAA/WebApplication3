namespace OrderService.Domain.Entities
{
    public class OrderCreatedEvent
    {
        public Guid OrderId { get; set; }

        public Guid UserId { get; set; }

        public Guid ProductId { get; set; }

        public int Quantity { get; set; }

        public string Category { get; set; }

        public string Text { get; set; }

        public OrderCreatedEvent(Guid orderId, Guid userId, Guid productId, int quantity, string category, string text)
        {
            OrderId = orderId;
            UserId = userId;
            ProductId = productId;
            Quantity = quantity;
            Category = category;
            Text = text;
        }

        public override string ToString()
        {
            return $"Сообщение {typeof(OrderCreatedEvent)} - OrderId: {OrderId} - UserId: {UserId} - ProductId: {ProductId} - Quantity: {Quantity} - Category: {Category} - Text: {Text}";
        }
    }
}