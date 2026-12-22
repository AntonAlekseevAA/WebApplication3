using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderService.Domain.Entities;
using System.Collections.Concurrent;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace OrderService.Tests
{
    public class TestWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly PostgreSqlContainer _postgreSqlContainer = new PostgreSqlBuilder().WithImage("postgres:16-alpine")
                .WithDatabase("orders_test_db")
                .WithUsername("postgres")
                .WithPassword("postgres")
                .Build();
        private RabbitMqContainer _rabbitMqContainer = new RabbitMqBuilder().WithImage("rabbitmq:3-management-alpine")
                .WithUsername("guest")
                .WithPassword("guest")
                .Build();

        public ConcurrentBag<OrderCreatedEvent> ReceivedEvents { get; } = new();

        public string RabbitMqConnectionString => _rabbitMqContainer.GetConnectionString();

        public async Task InitializeAsync()
        {
            await _postgreSqlContainer.StartAsync();
            await _rabbitMqContainer.StartAsync();

            Environment.SetEnvironmentVariable("ConnectionStrings__RabbitMq", _rabbitMqContainer.GetConnectionString());

            /*using var scope = Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await dbContext.Database.MigrateAsync();*/
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await _postgreSqlContainer.StopAsync();
            await _rabbitMqContainer.StopAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            /* builder.ConfigureTestServices(services =>
            {
                services.RemoveAll(typeof(DbContextOptions<AppDbContext>));
                services.RemoveAll(typeof(AppDbContext));

                services.AddDbContext<AppDbContext>(options =>
                    options.UseNpgsql(_postgreSqlContainer.GetConnectionString()));

                services.RemoveAll(typeof(RabbitMQ.Client.IConnectionFactory));
                services.RemoveAll(typeof(IConnection));

                services.AddSingleton<RabbitMQ.Client.IConnectionFactory>(_ => new ConnectionFactory
                {
                    Uri = new Uri(_rabbitMqContainer.GetConnectionString())
                });
            }); */

            builder.ConfigureTestServices(services =>
            {
                // services.AddSingleton(ReceivedEvents);
                services.AddOptions<MassTransitHostOptions>()
                    .Configure(options =>
                        options.WaitUntilStarted = true);
                /*services.AddMassTransit(x =>
                {
                    x.AddConsumer<TestOrderCreatedConsumer>();
                });*/
            });

            builder.ConfigureAppConfiguration((context, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = _postgreSqlContainer.GetConnectionString(),
                    ["ConnectionStrings:RabbitMq"] = _rabbitMqContainer.GetConnectionString()
                });
            });
        }
    }
}