using GatewayService.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderService.Contracts;

namespace GatewayService.Consumers;

public sealed class OrderStatusChangedConsumer(
    GatewayDbContext dbContext,
    ILogger<OrderStatusChangedConsumer> logger) : IConsumer<OrderStatusChangedEvent>
{
    public async Task Consume(ConsumeContext<OrderStatusChangedEvent> context)
    {
        var msg = context.Message;

        var intake = await dbContext.IntakeRequests
            .FirstOrDefaultAsync(x => x.Id == msg.IntakeId || x.OrderId == msg.OrderId, context.CancellationToken);

        if (intake is null)
        {
            logger.LogWarning(
                "Получено событие OrderStatusChanged для неизвестной заявки IntakeId={IntakeId}, OrderId={OrderId}",
                msg.IntakeId, msg.OrderId);
            return;
        }

        // Идемпотентность: если заявка уже в финальном статусе заказа — игнорируем повторное сообщение
        if (intake.Status is IntakeStatus.Completed or IntakeStatus.Failed)
        {
            logger.LogInformation(
                "Событие OrderStatusChanged для заявки {IntakeId} уже обработано (статус {Status})",
                intake.Id, intake.Status);
            return;
        }

        if (string.Equals(msg.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            intake.MarkOrderCompleted(msg.OrderId);
        }
        else
        {
            intake.MarkOrderFailed(msg.Reason ?? $"Order status: {msg.Status}");
        }

        await dbContext.SaveChangesAsync(context.CancellationToken);

        logger.LogInformation(
            "Статус заявки {IntakeId} обновлён на {Status} по событию из RabbitMQ (OrderId={OrderId})",
            intake.Id, intake.Status, msg.OrderId);
    }
}