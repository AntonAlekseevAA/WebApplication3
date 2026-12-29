using System.Security.Claims;
using System.Text.Json;
using AuthService.Data;
using AuthService.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenIddict.Abstractions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddDbContext<AuthDbContext>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("AuthDb"));
    options.UseOpenIddict();
});

// 1. Аутентификация: Cookie для временной сессии редиректа + OIDC клиент к Keycloak
builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
})
.AddCookie()
.AddOpenIdConnect("Keycloak", options =>
{
    var kcSection = builder.Configuration.GetSection("Keycloak");
    options.Authority = kcSection["Authority"] ?? "http://localhost:8080/realms/intake-realm";
    options.MetadataAddress = kcSection["MetadataAddress"] ?? "http://keycloak:8080/realms/intake-realm/.well-known/openid-configuration";
    options.ClientId = kcSection["ClientId"] ?? "openiddict-gateway";
    options.ClientSecret = kcSection["ClientSecret"] ?? "openiddict-gateway-secret";
    options.RequireHttpsMetadata = false;
    options.ResponseType = OpenIdConnectResponseType.Code;
    options.SaveTokens = true;
    options.CallbackPath = "/callback/login/keycloak";

    options.Scope.Clear();
    options.Scope.Add("openid");
    options.Scope.Add("profile");
    options.Scope.Add("email");

    // Подменяем localhost:8080 на keycloak:8080 для запросов контейнер -> контейнер (обмен code на token и JWKS)
    var internalHost = kcSection["InternalHost"] ?? "http://keycloak:8080";
    options.BackchannelHttpHandler = new KeycloakDockerBackchannelHandler(internalHost);

    options.Events = new OpenIdConnectEvents
    {
        OnTokenValidated = ctx =>
        {
            var logger = ctx.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
            var allClaims = string.Join(", ", ctx.Principal!.Claims.Select(c => $"{c.Type}={c.Value}"));
            logger.LogInformation("=== KEYCLOAK CLAIMS: {Claims} ===", allClaims);

            if (ctx.Principal?.Identity is ClaimsIdentity identity)
            {
                // Читаем realm_access напрямую из сырого JWT от Keycloak (ctx.SecurityToken)
                var rawRealmAccess = ctx.SecurityToken?.Claims.FirstOrDefault(c => c.Type == "realm_access")?.Value
                                     ?? ctx.Principal.FindFirst("realm_access")?.Value;

                if (!string.IsNullOrEmpty(rawRealmAccess))
                {
                    using var doc = JsonDocument.Parse(rawRealmAccess);
                    if (doc.RootElement.TryGetProperty("roles", out var rolesElement))
                    {
                        foreach (var role in rolesElement.EnumerateArray())
                        {
                            var roleName = role.GetString();
                            if (!string.IsNullOrWhiteSpace(roleName))
                            {
                                identity.AddClaim(new Claim(ClaimTypes.Role, roleName));
                            }
                        }
                    }
                }
            }
            return Task.CompletedTask;
        }
    };
});

// 2. Сервер OpenIddict (выписывает наши собственные JWT-токены и хранит их в БД auth)
builder.Services.AddOpenIddict()
    .AddCore(options =>
    {
        options.UseEntityFrameworkCore()
               .UseDbContext<AuthDbContext>();
    })
    .AddServer(options =>
    {
        options.SetAuthorizationEndpointUris("/connect/authorize")
               .SetTokenEndpointUris("/connect/token")
               .SetUserInfoEndpointUris("/connect/userinfo");

        options.AllowAuthorizationCodeFlow()
               .AllowClientCredentialsFlow()
               .AllowRefreshTokenFlow();

        options.RegisterScopes(
            OpenIddictConstants.Scopes.OpenId,
            OpenIddictConstants.Scopes.Profile,
            OpenIddictConstants.Scopes.Email,
            OpenIddictConstants.Scopes.Roles);

        options.AddDevelopmentEncryptionCertificate()
               .AddDevelopmentSigningCertificate();

        options.UseAspNetCore()
               .EnableAuthorizationEndpointPassthrough()
               .EnableTokenEndpointPassthrough()
               .EnableUserInfoEndpointPassthrough()
               .DisableTransportSecurityRequirement(); // Разрешаем HTTP внутри локального Docker

        options.DisableAccessTokenEncryption();
    })
    .AddValidation(options =>
    {
        options.UseLocalServer();
        options.UseAspNetCore();
    });

builder.Services.AddHostedService<OpenIddictClientSeeder>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    await db.Database.MigrateAsync();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
