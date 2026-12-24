using MassTransit;
using OrderService.Domain.Entities;
using System.Collections.Concurrent;

namespace OrderService.Tests
{
    public class TestOrderCreatedConsumer(ConcurrentBag<OrderCreatedEvent> receivedEvents) : IConsumer<OrderCreatedEvent>
    {
        public Task Consume(ConsumeContext<OrderCreatedEvent> context)
        {
            receivedEvents.Add(context.Message);
            return Task.CompletedTask;
        }
    }
}