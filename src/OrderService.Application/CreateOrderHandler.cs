using MediatR;
using Microsoft.Extensions.Logging;
using OrderService.Domain;
using OrderService.Domain.Entities;
using OrderService.Infrastructure;
using System.Diagnostics;
using System.Text.Json;

namespace OrderService.Application
{
    public sealed class CreateOrderRequest : IRequest<Guid>
    {
        public Guid UserId { get; set; }

        public Guid ProductId { get; set; }

        public int Quantity { get; set; }

        public Guid IdempotencyKey { get; set; }

        public required string Category { get; set; }

        public required string Text { get; set; }

        public override string ToString()
        {
            return $"{nameof(CreateOrderRequest)} - {this.UserId} - {this.ProductId} - {this.Quantity} - {this.IdempotencyKey} - {this.Category} - {this.Text}";
        }
    }

    public sealed class CreateOrderHandler(AppDbContext context, ILogger<CreateOrderHandler> logger) : IRequestHandler<CreateOrderRequest, Guid>
    {
        public async Task<Guid> Handle(CreateOrderRequest request, CancellationToken cancellationToken)
        {
            logger.LogInformation("В хендлер пришла команда: {Command}", request.ToString());

            var order = new Order(Guid.CreateVersion7(), request.UserId, request.ProductId, request.Quantity, request.Category, request.Text);

            var integrationEvent = new OrderCreatedEvent(order.Id, order.UserId, order.ProductId, request.Quantity, request.Category, request.Text);

            var outboxMessage = new OutboxMessage(
            id: Guid.NewGuid(),
            type: nameof(OrderCreatedEvent),
            payload: JsonSerializer.Serialize(integrationEvent),
            createdAtUtc: DateTime.UtcNow,
            traceId: Activity.Current?.Id,
            request.IdempotencyKey);

            context.Orders.Add(order);
            context.OutboxMessages.Add(outboxMessage);
            await context.SaveChangesAsync();

            logger.LogInformation("Заказ {OrderId} для пользователя {UserId} сохранён в БД", order.Id, order.UserId);
            return await Task.FromResult(order.Id);
        }
    }
}