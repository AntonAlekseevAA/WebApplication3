using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace OrderService.BackgroundJobs;

public sealed class IdempotencyCleanupJob(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<IdempotencyCleanupJob> logger) : BackgroundService
{
    private string? _cachedToken;
    private DateTime _tokenExpiresAtUtc = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Для быстрой проверки работы в Docker ставим 2 минуты (в проде — 1-6 часов)
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));

        // Даём AuthService и GatewayService 10 секунд на запуск при старте docker-compose
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

        do
        {
            try
            {
                await RunCleanupCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ошибка при выполнении фоновой очистки IdempotencyKeys");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunCleanupCycleAsync(CancellationToken ct)
    {
        var token = await GetAccessTokenAsync(ct);

        var gatewayUrl = configuration["Gateway:BaseUrl"] ?? "http://gateway-service:8080";
        var client = httpClientFactory.CreateClient();

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"{gatewayUrl}/admin/idempotency/expired?olderThanHours=24");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<CleanupResponse>(ct);
        logger.LogInformation(
            "Фоновая очистка IdempotencyKeys выполнена: очищено {Count} записей (cutoff: {Cutoff})",
            result?.CleanedCount ?? 0,
            result?.CutoffUtc);
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        // Используем закэшированный токен, пока до истечения осталось больше 60 секунд
        if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow.AddSeconds(60) < _tokenExpiresAtUtc)
            return _cachedToken;

        var authUrl = configuration["Auth:BaseUrl"] ?? "http://auth-service:8080";
        var clientId = configuration["Auth:ClientId"] ?? "cleanup-worker";
        var clientSecret = configuration["Auth:ClientSecret"] ?? "cleanup-worker-secret-2026";

        var client = httpClientFactory.CreateClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        });

        using var response = await client.PostAsync($"{authUrl}/connect/token", form, ct);
        response.EnsureSuccessStatusCode();

        var tokenDto = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
            ?? throw new InvalidOperationException("Не удалось прочитать ответ от /connect/token.");

        _cachedToken = tokenDto.AccessToken;
        _tokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(tokenDto.ExpiresIn);

        logger.LogInformation(
            "Получен новый сервисный JWT-токен для {ClientId} (срок действия: {Seconds} сек)",
            clientId,
            tokenDto.ExpiresIn);

        return _cachedToken;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record CleanupResponse(int CleanedCount, DateTime CutoffUtc);
}