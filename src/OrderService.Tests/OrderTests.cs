using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderService.Contracts;
using OrderService.Domain.Entities;
using OrderService.Infrastructure;
using RabbitMQ.Client;
using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace OrderService.Tests
{
    [Collection("IntegrationTests")]
    public class OrderTests
    {
        private readonly TestWebApplicationFactory _factory;
        private readonly HttpClient _client;

        public OrderTests(TestWebApplicationFactory factory)
        {
            _factory = factory;
            _client = factory.CreateClient();
        }

        [Fact]
        public async Task CreateOrder_ShouldSaveOrderAndOutboxMessage_InDatabase()
        {
            var request = new CreateOrderApiRequest
            {
                UserId = Guid.NewGuid(),
                ProductId = Guid.NewGuid(),
                Quantity = 3,
                Category = "Задача",
                Text = "Необходимо сделать поля текст и категория обязательными.",
                IdempotencyKey = Guid.NewGuid()
            };

            var response = await _client.PostAsJsonAsync("/orders", request);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var createdOrder = await response.Content.ReadFromJsonAsync<OrderResponse>();
            var createdOrderId = createdOrder?.OrderId;
            Assert.NotEqual(Guid.Empty, createdOrderId);

            using var scope = _factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var orderInDb = await dbContext.Orders
                .FirstOrDefaultAsync(o => o.Id == createdOrderId);

            Assert.NotNull(orderInDb);
            Assert.Equal(request.UserId, orderInDb.UserId);
            Assert.Equal(request.ProductId, orderInDb.ProductId);
            Assert.Equal(request.Quantity, orderInDb.Quantity);

            var outboxMessage = await dbContext.OutboxMessages
                .FirstOrDefaultAsync(m => m.Payload.Contains(createdOrderId.ToString()));

            Assert.NotNull(outboxMessage);
        }

        [Fact]
        public async Task CreateOrder_ShouldPublishEventToRabbitMq_ViaOutboxWorker()
        {
            // var harness = _factory.Services.GetRequiredService<ITestHarness>();
            var factory = new ConnectionFactory { Uri = new Uri(_factory.RabbitMqConnectionString) };
            await using var connection = await factory.CreateConnectionAsync();
            await using var channel = await connection.CreateChannelAsync();

            var exchangeName = $"{typeof(OrderCreatedEvent).Namespace}:{nameof(OrderCreatedEvent)}";

            await channel.ExchangeDeclareAsync(exchangeName, ExchangeType.Fanout, durable: true);
            var queueDeclare = await channel.QueueDeclareAsync(queue: "", durable: false, exclusive: true, autoDelete: true);
            await channel.QueueBindAsync(queueDeclare.QueueName, exchangeName, routingKey: "");

            var request = new CreateOrderApiRequest
            {
                UserId = Guid.NewGuid(),
                ProductId = Guid.NewGuid(),
                Quantity = 5,
                Category = "Идея",
                Text = "Что если попробовать следующее? Подробности по ссылке",
                IdempotencyKey = Guid.NewGuid()
            };

            var response = await _client.PostAsJsonAsync("/orders", request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var createdOrder = await response.Content.ReadFromJsonAsync<OrderResponse>();
            var createdOrderId = createdOrder?.OrderId;

            var timeout = TimeSpan.FromSeconds(15);
            var start = DateTime.UtcNow;
            // OrderCreatedEvent? receivedEvent = null;
            string? receivedMessageBody = null;

            while(DateTime.UtcNow - start < timeout)
            {
                /* receivedEvent = _factory.ReceivedEvents.FirstOrDefault(e => e.OrderId == createdOrderId);
                if (receivedEvent != null)
                    break; */
                var result = await channel.BasicGetAsync(queueDeclare.QueueName, autoAck: true);
                if (result != null)
                {
                    receivedMessageBody = Encoding.UTF8.GetString(result.Body.ToArray());
                    if (receivedMessageBody.Contains(createdOrderId.ToString()))
                        break;
                }

                await Task.Delay(200);
            }

            // Assert.NotNull(receivedEvent);
            Assert.NotNull(receivedMessageBody);
            Assert.Contains(createdOrderId.ToString(), receivedMessageBody);

            /*var published = await harness.Published.Any<OrderCreatedEvent>(x =>
                x.Context?.Message.OrderId == createdOrderId);*/

            // Assert.True(published, $"Событие {typeof(OrderCreatedEvent)} не было опубликовано в RabbitMQ");

            using var scope = _factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var outboxMessage = await dbContext.OutboxMessages
                .FirstOrDefaultAsync(m => m.Payload.Contains(createdOrderId.ToString()));

            Assert.NotNull(outboxMessage);
            Assert.NotNull(outboxMessage.ProcessedAtUtc);
        }
    }
}