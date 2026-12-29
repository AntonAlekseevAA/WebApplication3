using AuthService.Data;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace AuthService.Services;

public sealed class OpenIddictClientSeeder(IServiceProvider serviceProvider) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await context.Database.EnsureCreatedAsync(cancellationToken);

        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        // 1. Клиент для интерактивного входа пользователей (Authorization Code + PKCE)
        if (await manager.FindByClientIdAsync("gateway-web-client", cancellationToken) is null)
        {
            await manager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "gateway-web-client",
                ClientType = ClientTypes.Public,
                DisplayName = "Gateway Web / Swagger Client",
                RedirectUris = { new Uri("http://localhost:5000/swagger/oauth2-redirect.html"), new Uri("https://pstmn.io") },
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Scopes.Email,
                    Permissions.Scopes.Profile,
                    Permissions.Scopes.Roles
                }
            }, cancellationToken);
        }

        // 2. Сервисный аккаунт для фоновой джобы очистки (Client Credentials)
        if (await manager.FindByClientIdAsync("cleanup-worker", cancellationToken) is null)
        {
            await manager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "cleanup-worker",
                ClientSecret = "cleanup-worker-secret-2026",
                DisplayName = "Background Idempotency Cleanup Worker",
                Permissions =
                {
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.ClientCredentials,
                    Permissions.Scopes.Roles
                }
            }, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}