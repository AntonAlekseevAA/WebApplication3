using System;
using System.Collections.Generic;
using System.Text;

namespace OrderService.Domain
{
    public sealed class Order
    {
        private Order() { }

        public Order(Guid id, Guid userId, Guid productId, int quantity, string category, string text)
        {
            this.Id = id;
            this.UserId = userId;
            this.ProductId = productId;
            this.Category = category;
            this.Text = text;

            if (quantity > 0)
            {
                this.Quantity = quantity;
            }
            else
            {
                throw new ArgumentException(nameof(quantity));
            }

            Id = Guid.CreateVersion7();
            Status = OrderStatus.Created;
            CreatedAtUtc = DateTime.UtcNow;
        }

        public Guid Id { get; private set; }

        public Guid UserId { get; private set; }

        public Guid ProductId { get; private set; }

        public int Quantity { get; private set; }

        public string Category { get; set; }

        public string Text { get; set; }

        public OrderStatus Status { get; private set; }

        public DateTime CreatedAtUtc { get; private set; }

        public void Confirm() => Status = OrderStatus.Confirmed;
    }
}