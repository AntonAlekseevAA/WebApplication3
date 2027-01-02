using GatewayService.Data;
using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;
using WireMock.Server;

namespace GatewayService.IntegrationTests;

public sealed class GatewayWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("gateway_test_db")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public WireMockServer MlServiceMock { get; private set; } = null!;
    public WireMockServer OrderServiceMock { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        MlServiceMock = WireMockServer.Start();
        OrderServiceMock = WireMockServer.Start();

        // Применяем миграции к чистой БД в контейнере
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        await dbContext.Database.MigrateAsync();

        IntakeRequest intakeRequest = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "testText", DateTime.UtcNow, Guid.CreateVersion7().ToString());
        intakeRequest.MarkAsCreated("Задача", 1.0, Guid.CreateVersion7());
        intakeRequest.MarkAsManualReview("Задача", 1.0);
        dbContext.IntakeRequests.Add(intakeRequest);
        await dbContext.SaveChangesAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _postgres.GetConnectionString(),
                ["Services:MlServiceUrl"] = MlServiceMock.Url,
                ["Services:OrderServiceUrl"] = OrderServiceMock.Url
            });
        });

        builder.ConfigureServices(services =>
        {
            services.AddMassTransitTestHarness();

            services.RemoveAll<AuthenticationHandler<AuthenticationSchemeOptions>>();
            services
                .AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.Scheme;
                    options.DefaultChallengeScheme = TestAuthHandler.Scheme;
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
        });

        builder.ConfigureTestServices(_ =>
        {
            // строка подключения к контейнеру postgres
            builder.UseSetting("ConnectionStrings:DefaultConnection", _postgres.GetConnectionString());
        });
    }

    public new async Task DisposeAsync()
    {
        MlServiceMock?.Stop();
        MlServiceMock?.Dispose();
        OrderServiceMock?.Stop();
        OrderServiceMock?.Dispose();

        await _postgres.DisposeAsync();
        await base.DisposeAsync();
    }
}