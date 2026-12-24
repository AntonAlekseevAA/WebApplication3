using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using OrderService.Infrastructure;

namespace OrderService.Tests
{
    [Collection("IntegrationTests")]
    public class InfrastructureSmokeTests
    {
        private readonly TestWebApplicationFactory _factory;

        public InfrastructureSmokeTests(TestWebApplicationFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task Containers_ShouldStart_AndAcceptConnections()
        {
            using var scope = _factory.Services.CreateScope();
            var provider = scope.ServiceProvider;

            var dbContext = provider.GetRequiredService<AppDbContext>();
            var canConnectToDb = await dbContext.Database.CanConnectAsync();
            Assert.True(canConnectToDb, "Не удалось подключиться к тестовому контейнеру PostgreSQL");

            var bus = provider.GetRequiredService<IBus>();
            Assert.Equal("rabbitmq", bus.Address.Scheme);
        }
    }
}