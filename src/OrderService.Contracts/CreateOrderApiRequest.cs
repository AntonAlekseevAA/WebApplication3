using System;

namespace OrderService.Contracts
{
    public class CreateOrderApiRequest
    {
        public Guid UserId { get; set; }

        public Guid ProductId { get; set; }

        public int Quantity { get; set; }

        public Guid IdempotencyKey { get; set; }

        public string Category { get; set; }

        public string Text { get; set; }

        public override string ToString()
        {
            return $"{nameof(CreateOrderApiRequest)} - {this.UserId} - {this.ProductId} - {this.Quantity} - {this.IdempotencyKey} - {this.Category} - {this.Text}";
        }
    }
}