using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace AuthService.Controllers;

public sealed class AuthorizationController : Controller
{
    [HttpGet("~/connect/authorize")]
    [HttpPost("~/connect/authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("Не удалось получить запрос OpenIddict.");

        // Проверяем, вошёл ли пользователь через Keycloak
        var result = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!result.Succeeded)
        {
            // Отправляем пользователя на страницу логина Keycloak
            return Challenge(
                authenticationSchemes: ["Keycloak"],
                properties: new AuthenticationProperties
                {
                    RedirectUri = Request.PathBase + Request.Path + QueryString.Create(
                        Request.HasFormContentType ? Request.Form.ToList() : Request.Query.ToList())
                });
        }

        var identity = new ClaimsIdentity(
            authenticationType: TokenValidationParameters.DefaultAuthenticationType,
            nameType: Claims.Name,
            roleType: Claims.Role);

        var subject = result.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? result.Principal.FindFirstValue(Claims.Subject)
                      ?? throw new InvalidOperationException("В токене Keycloak отсутствует sub.");

        identity.SetClaim(Claims.Subject, subject)
                .SetClaim(Claims.Name, result.Principal.FindFirstValue("preferred_username") ?? subject)
                .SetClaim(Claims.Email, result.Principal.FindFirstValue(ClaimTypes.Email));

        // Переносим роли (Manager, User) из Keycloak в наш токен OpenIddict
        foreach (var role in result.Principal.FindAll(ClaimTypes.Role))
        {
            identity.AddClaim(Claims.Role, role.Value);
        }

        identity.SetScopes(request.GetScopes());
        identity.SetDestinations(GetDestinations);

        // OpenIddict автоматически сохранит авторизацию и сгенерирует code/token в PostgreSQL!
        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpPost("~/connect/token")]
    [Produces("application/json")]
    public async Task<IActionResult> Exchange()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("Не удалось получить запрос OpenIddict.");

        // 1. Поток сервисного аккаунта (Client Credentials: client_id + client_secret)
        if (request.IsClientCredentialsGrantType())
        {
            var identity = new ClaimsIdentity(
                authenticationType: TokenValidationParameters.DefaultAuthenticationType,
                nameType: Claims.Name,
                roleType: Claims.Role);

            identity.SetClaim(Claims.Subject, request.ClientId!)
                    .SetClaim(Claims.Name, request.ClientId!)
                    .SetClaim(Claims.Role, "SystemCleanup");

            identity.SetScopes(request.GetScopes());
            identity.SetDestinations(GetDestinations);

            return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        // 2. Обмен Authorization Code или Refresh Token на новый JWT-токен
        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var result = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            var identity = new ClaimsIdentity(
                result.Principal!.Claims,
                authenticationType: TokenValidationParameters.DefaultAuthenticationType,
                nameType: Claims.Name,
                roleType: Claims.Role);

            identity.SetDestinations(GetDestinations);

            return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        throw new InvalidOperationException("Указанный grant_type не поддерживается.");
    }

    private static IEnumerable<string> GetDestinations(Claim claim)
    {
        yield return Destinations.AccessToken;

        if (claim.Type is Claims.Name or Claims.Email or Claims.Role)
            yield return Destinations.IdentityToken;
    }
}