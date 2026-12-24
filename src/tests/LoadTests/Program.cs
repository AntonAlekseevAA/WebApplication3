using System.Text;
using System.Text.Json;
using NBomber.CSharp;
using NBomber.Http.CSharp;

internal class Program
{
    private static void Main(string[] args)
    {
        var sampleTexts = new[]
        {
            "Нужно срочно починить выгрузку отчётов в Excel за прошлый квартал",
            "Было бы круто добавить тёмную тему в личный кабинет пользователя",
            "Купите гараж недорого срочно звоните по телефону 88005553535",
            "Не совсем понятно, как работает эта кнопка на странице оплаты",
            "Добавить интеграцию с Telegram-ботом для уведомлений о статусе заказа"
        };

        using var httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:5071"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        // Сценарий 1: Синхронный /classify ("До")
        var syncScenario = Scenario.Create("sync_classify", async context =>
        {
            var text = sampleTexts[Random.Shared.Next(sampleTexts.Length)];
            var json = JsonSerializer.Serialize(new { Text = text });
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var request = Http.CreateRequest("POST", "/intake/sync")
                .WithBody(content);

            // return await Http.Send(httpClient, request);
            return await httpClient.SendRequest(request);
        })
        .WithWarmUpDuration(TimeSpan.FromSeconds(3))
        .WithLoadSimulations(
            Simulation.Inject(rate: 150, interval: TimeSpan.FromSeconds(1), during: TimeSpan.FromSeconds(15))
        );

        // Сценарий 2: Асинхронный /api/intake ("После")
        var asyncScenario = Scenario.Create("async_intake_outbox", async context =>
        {
            var text = sampleTexts[Random.Shared.Next(sampleTexts.Length)];
            var json = JsonSerializer.Serialize(new { Text = text });
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var request = Http.CreateRequest("POST", "/classify")
                .WithBody(content);

            // return await Http.Send(httpClient, request);
            return await httpClient.SendRequest(request);
        })
        .WithWarmUpDuration(TimeSpan.FromSeconds(3))
        .WithLoadSimulations(
            Simulation.Inject(rate: 150, interval: TimeSpan.FromSeconds(1), during: TimeSpan.FromSeconds(15))
        );

        // Запускаем сначала синхронный, потом асинхронный (или по очереди)
        NBomberRunner
            // .RegisterScenarios(syncScenario, asyncScenario)
            // .RegisterScenarios(syncScenario)
             .RegisterScenarios(asyncScenario)
            .Run();
    }
}