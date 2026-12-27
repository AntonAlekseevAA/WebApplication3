using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OrderService.Contracts;
using OrderService.Domain.Entities;

namespace OrderService.Infrastructure.Consumers
{
    public class OrderCreatedConsumer(AppDbContext dbContext, IPublishEndpoint publishEndpoint, ILogger<OrderCreatedConsumer> logger) : IConsumer<OrderCreatedEvent>
    {
        public async Task Consume(ConsumeContext<OrderCreatedEvent> context)
        {
            var traceId = context.Headers.Get<string>("TraceId");
            var idempotencyKey = new Guid(context.Headers.Get<string>("Idempotency-Key"));

            using (Serilog.Context.LogContext.PushProperty("TraceId", traceId))
            {
                logger.LogInformation("Получено сообщение {MessageId}", context.Message.ToString());

                var order = await dbContext.Orders.FirstOrDefaultAsync(x => x.Id == context.Message.OrderId);

                if (order is null)
                {
                    throw new InvalidOperationException($"Заказ {context.Message.OrderId} не найден");
                }

                if (order.Status == Domain.OrderStatus.Confirmed)
                    return;

                order.Confirm();

                var record = await dbContext.IdempotencyKeys.FirstOrDefaultAsync(k => k.Key == idempotencyKey);
                if (record == null)
                {
                    logger.LogError("Запись с Idempotency-key: {IdempotencyKey} не найдена в таблице IdempotencyKeys", idempotencyKey);
                    return;
                }

                record.UpdateStatus(Domain.IdempotencyKeyStatus.Processed);
                await dbContext.SaveChangesAsync();

                logger.LogInformation("Консьюмер успешно обработал заказ {OrderId}", context.Message.OrderId);

                await publishEndpoint.Publish(new OrderStatusChangedEvent(
                    Guid.CreateVersion7(),
                    order.Id,
                    idempotencyKey,
                    "Completed",
                    null,
                    DateTime.UtcNow));
            }
        }
    }
}