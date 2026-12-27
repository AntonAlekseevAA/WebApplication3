using GatewayService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace GatewayService.IntegrationTests;

public sealed class IntakePipelineTests : IClassFixture<GatewayWebApplicationFactory>, IAsyncLifetime
{
    private readonly GatewayWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public IntakePipelineTests(GatewayWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    // Перед каждым тестом очищаем WireMock и таблицы БД для полной изоляции
    public async Task InitializeAsync()
    {
        _factory.MlServiceMock.Reset();
        _factory.OrderServiceMock.Reset();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        await db.Database.ExecuteSqlRawAsync("""TRUNCATE TABLE "OutboxMessages", "IntakeRequests";""");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PostIntake_WhenValidTask_ShouldClassifyAndCreateOrderViaOutbox()
    {
        // Arrange
        var expectedOrderId = Guid.NewGuid();
        var text = "Срочно починить выгрузку отчётов в Excel";

        SetupMlMock(text, labelName: "Задача", confidence: 0.95, labelId: 0);

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBodyAsJson(new { orderId = expectedOrderId }));

        // Act
        var postResponse = await PostClassifyAsync(text);
        Assert.Equal(HttpStatusCode.Accepted, postResponse.StatusCode);

        var acceptedBody = await postResponse.Content.ReadFromJsonAsync<AcceptedIntakeDto>();
        Assert.NotNull(acceptedBody);

        // Ждём, пока фоновый воркер обработает сообщение (таймаут 10 сек)
        var finalState = await WaitForFinalStatusAsync(acceptedBody.IntakeId, TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal("Created", finalState.Status);
        Assert.Equal("Задача", finalState.Category);
        Assert.Equal(expectedOrderId, finalState.OrderId);

        // Проверяем, что в OrderService ушёл ровно 1 запрос с IdempotencyKey == IntakeId
        var orderRequests = _factory.OrderServiceMock.LogEntries.ToList();
        Assert.Single(orderRequests);
        Assert.Contains(acceptedBody.IntakeId.ToString(), orderRequests[0].RequestMessage.Body!);
    }

    [Theory]
    [InlineData("Купите гараж недорого 88005553535", 2, "Спам/Шум", 0.93, "RejectedAsSpam")]
    [InlineData("Непонятная кнопка на странице", 0, "Задача", 0.62, "ManualReview")]
    public async Task PostIntake_WhenSpamOrLowConfidence_ShouldNotCallOrderService(
        string text, int labelId, string labelName, double confidence, string expectedStatus)
    {
        // Arrange
        SetupMlMock(text, labelName, confidence, labelId: labelId);

        // Act
        var postResponse = await PostClassifyAsync(text);
        var acceptedBody = await postResponse.Content.ReadFromJsonAsync<AcceptedIntakeDto>();

        var finalState = await WaitForFinalStatusAsync(acceptedBody!.IntakeId, TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(expectedStatus, finalState.Status);
        Assert.Null(finalState.OrderId);
        Assert.Empty(_factory.OrderServiceMock.LogEntries); // OrderService ни разу не вызывался!
    }

    [Fact]
    public async Task PostIntake_WhenClassifierReturnsManualReview_ShouldCreateOrderAfterManualReviewCall()
    {
        // Arrange
        var expectedOrderId = Guid.NewGuid();
        var text = "Пригласить гостей за столик бесплатно.";

        const string expectedCategory = "Задача";
        SetupMlMock(text, labelName: expectedCategory, confidence: 0.65, labelId: 0);

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBodyAsJson(new { orderId = expectedOrderId }));

        // Act
        var postResponse = await PostClassifyAsync(text);
        var acceptedBody = await postResponse.Content.ReadFromJsonAsync<AcceptedIntakeDto>();

        var state = await WaitForFinalStatusAsync(acceptedBody!.IntakeId, TimeSpan.FromSeconds(10));

        Assert.Equal("ManualReview", state.Status);
        Assert.Equal(expectedCategory, state.Category);
        Assert.Null(state.OrderId);

        var postResponseManualApprove1 =
            await _client.PostAsJsonAsync($"/intake/{acceptedBody.IntakeId}/resolve", new { Approve = true, Category = expectedCategory });
        var postResponseManualApprove2 =
            await _client.PostAsJsonAsync($"/intake/{acceptedBody.IntakeId}/resolve", new { Approve = true, Category = expectedCategory });

        Assert.Equal(HttpStatusCode.Accepted, postResponseManualApprove1.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, postResponseManualApprove2.StatusCode);

        var reviewBody = await postResponseManualApprove1.Content.ReadFromJsonAsync<ManualIntakeReviewDto>();
        Assert.Equal(acceptedBody.IntakeId, reviewBody!.IntakeId);
        Assert.Equal(expectedCategory, reviewBody.Category);
        Assert.Equal(IntakeStatus.PendingClassification.ToString(), reviewBody.Status);

        state = await WaitForFinalStatusAsync(reviewBody!.IntakeId, TimeSpan.FromSeconds(10));

        Assert.Equal(IntakeStatus.Created.ToString(), state.Status);
        Assert.Equal(expectedCategory, state.Category);
        Assert.Equal(1.0, state.Confidence);
        Assert.Equal(expectedOrderId, state.OrderId);

        Assert.Single(_factory.MlServiceMock.LogEntries);
    }

    [Fact]
    public async Task PostIntake_WhenOrderServiceReturns202Then201_ShouldRetryViaOutboxAndSucceed()
    {
        // Arrange
        var expectedOrderId = Guid.NewGuid();
        var text = "Добавить тёмную тему в личный кабинет";

        SetupMlMock(text, labelName: "Идея", confidence: 0.91, labelId: 1);

        // Сценарий WireMock: 1-й вызов -> 202 Accepted (InProgress), 2-й вызов -> 201 Created
        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .InScenario("IdempotencyInProgress")
            .WillSetStateTo("FirstAttemptDone")
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.Accepted));

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .InScenario("IdempotencyInProgress")
            .WhenStateIs("FirstAttemptDone")
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBodyAsJson(new { orderId = expectedOrderId }));

        // Act
        var postResponse = await PostClassifyAsync(text);
        var acceptedBody = await postResponse.Content.ReadFromJsonAsync<AcceptedIntakeDto>();

        var finalState = await WaitForFinalStatusAsync(acceptedBody!.IntakeId, TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal("Created", finalState.Status);
        Assert.Equal(expectedOrderId, finalState.OrderId);
        Assert.Equal(2, _factory.OrderServiceMock.LogEntries.Count());

        // Проверяем в БД, что OutboxMessage зафиксировал 1 ретрай
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var outboxMsg = await db.OutboxMessages.SingleAsync();
        Assert.Equal(1, outboxMsg.RetryCount);
        Assert.NotNull(outboxMsg.ProcessedAtUtc);
    }

    [Fact]
    public async Task PostIntakeBatch_WhenMixedMessages_ShouldProcessAllConcurrentlyWithoutDuplicates()
    {
        var items = new[]
        {
            (Text: "Задача 1: обновить сертификаты", LabelId: 0, LabelName: "Задача", Confidence: 0.95, ExpectedStatus: "Created"),
            (Text: "Спам 1: казино онлайн", LabelId: 2, LabelName: "Спам/Шум", Confidence: 0.96, ExpectedStatus: "RejectedAsSpam"),
            (Text: "Задача 2: настроить бэкапы", LabelId: 0, LabelName: "Задача", Confidence: 0.91, ExpectedStatus: "Created"),
            (Text: "Непонятно 1: хм", LabelId: 2, LabelName: "Спам/Шум", Confidence: 0.65, ExpectedStatus: "ManualReview"),
            (Text: "Задача 3: добавить логи", LabelId: 0, LabelName: "Задача", Confidence: 0.94, ExpectedStatus: "Created")
        };

        _factory.MlServiceMock
            .Given(Request.Create().WithPath("/predict_batch").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.OK)
                .WithBody(request =>
                {
                    var body = JsonSerializer.Deserialize<JsonElement>(request.Body!);
                    var texts = body.GetProperty("texts").EnumerateArray().Select(x => x.GetString()!).ToList();

                    var results = texts.Select(t =>
                    {
                        var match = items.First(i => i.Text == t);
                        return new
                        {
                            text = t,
                            label_id = match.LabelId,
                            label_name = match.LabelName,
                            is_confident = match.Confidence >= 0.8,
                            confidence = match.Confidence,
                            probabilities = new Dictionary<string, double> { [match.LabelName] = match.Confidence }
                        };
                    });

                    return JsonSerializer.Serialize(results);
                }));

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBody(_ => JsonSerializer.Serialize(new { orderId = Guid.NewGuid() })));

        // Act
        var postResponse = await PostClassifyBatchAsync(items.Select(x => x.Text).ToList());
        Assert.Equal(HttpStatusCode.Accepted, postResponse.StatusCode);

        var batchResult = await postResponse.Content.ReadFromJsonAsync<AcceptedBatchDto>();
        Assert.NotNull(batchResult);
        Assert.Equal(5, batchResult.IntakeIds.Count);

        var finalStates = await Task.WhenAll(
            batchResult.IntakeIds.Select(id => WaitForFinalStatusAsync(id, TimeSpan.FromSeconds(10))));

        // Assert
        Assert.Equal(3, finalStates.Count(x => x.Status == "Created" && x.OrderId is not null));
        Assert.Equal(1, finalStates.Count(x => x.Status == "RejectedAsSpam" && x.OrderId is null));
        Assert.Equal(1, finalStates.Count(x => x.Status == "ManualReview" && x.OrderId is null));
        Assert.Equal(3, _factory.OrderServiceMock.LogEntries.Count());
    }

    [Fact]
    public async Task PostClassify_ShouldCreateOneItem_WithSameIdempotencyKey()
    {
        // Arrange
        var expectedOrderId = Guid.NewGuid();
        var text = "Добавить тёмную тему в личный кабинет";

        SetupMlMock(text, labelName: "Идея", confidence: 0.91, labelId: 1);

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBodyAsJson(new { orderId = expectedOrderId }));

        var idempotencyKey = Guid.CreateVersion7().ToString();
        const int requestsCount = 10;

        // Act: создаём 10 отдельных параллельных запросов с одним заголовком
        var postTasks = Enumerable.Range(0, requestsCount)
            .Select(_ => PostClassifyAsync(text, idempotencyKey));

        var postResponses = await Task.WhenAll(postTasks);

        // Проверяем, что все 10 запросов завершились успешно (202 Accepted или 200 OK)
        Assert.All(postResponses, r => Assert.True(r.IsSuccessStatusCode));

        var acceptedBodies = await Task.WhenAll(postResponses
            .Select(r => r.Content.ReadFromJsonAsync<AcceptedIntakeDto>()));

        Assert.All(acceptedBodies, a => Assert.Equal(acceptedBodies[0]!.IntakeId, a!.IntakeId));

        // Assert: проверяем в БД, что сохранилась ровно 1 заявка с указанным ключом
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        var intakeRequest = await db.IntakeRequests.SingleAsync();
        Assert.Equal(idempotencyKey, intakeRequest.IdempotencyKey);
    }

    [Fact]
    public async Task OrderStatusChangedEvent_WhenPublishedTwice_ShouldUpdateIntakeToCompletedIdempotently()
    {
        // Arrange: создаём заявку и ждём, пока воркер переведёт её в статус Created
        var expectedOrderId = Guid.CreateVersion7();
        var text = "Настроить алерты в Grafana";

        SetupMlMock(text, labelName: "Задача", confidence: 0.95, labelId: 0);

        _factory.OrderServiceMock
            .Given(Request.Create().WithPath("/orders").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.Created)
                .WithBodyAsJson(new { orderId = expectedOrderId }));

        var postResponse = await PostClassifyAsync(text);
        var acceptedBody = await postResponse.Content.ReadFromJsonAsync<AcceptedIntakeDto>();
        var createdState = await WaitForFinalStatusAsync(acceptedBody!.IntakeId, TimeSpan.FromSeconds(10));
        Assert.Equal("Created", createdState.Status);

        var harness = _factory.Services.GetRequiredService<MassTransit.Testing.ITestHarness>();

        var statusChangedEvent = new OrderService.Contracts.OrderStatusChangedEvent(
            Guid.CreateVersion7(),
            expectedOrderId,
            acceptedBody.IntakeId,
            "Completed",
            null,
            DateTime.UtcNow);

        // Act: публикуем событие дважды (имитация at-least-once доставки из RabbitMQ)
        await harness.Bus.Publish(statusChangedEvent);
        await harness.Bus.Publish(statusChangedEvent);

        // Ждём обновления статуса в БД до Completed (работает независимо от порядка запуска тестов)
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        IntakeStatusDto? completedState = null;
        while (DateTime.UtcNow < deadline)
        {
            var resp = await _client.GetAsync($"/intake/{acceptedBody.IntakeId}");
            completedState = await resp.Content.ReadFromJsonAsync<IntakeStatusDto>();
            if (completedState?.Status == "Completed")
                break;
            await Task.Delay(100);
        }

        // Assert: проверяем, что сообщение было именно для этого IntakeId и статус стал Completed
        Assert.True(await harness.Consumed.Any<OrderService.Contracts.OrderStatusChangedEvent>(
            x => x.Context.Message.IntakeId == acceptedBody.IntakeId));

        Assert.NotNull(completedState);
        Assert.Equal("Completed", completedState.Status);
        Assert.Equal(expectedOrderId, completedState.OrderId);
    }

    private Task<HttpResponseMessage> PostClassifyAsync(string text, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/classify")
        {
            Content = JsonContent.Create(new { Text = text })
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey ?? Guid.CreateVersion7().ToString());
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostClassifyBatchAsync(IReadOnlyList<string> texts, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/classify/batch")
        {
            Content = JsonContent.Create(new { Texts = texts })
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey ?? Guid.CreateVersion7().ToString());
        return _client.SendAsync(request);
    }

    private async Task<IntakeStatusDto> WaitForFinalStatusAsync(Guid intakeId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var response = await _client.GetAsync($"/intake/{intakeId}");
            var dto = await response.Content.ReadFromJsonAsync<IntakeStatusDto>();

            if (dto is not null && dto.Status != "PendingClassification")
                return dto;

            await Task.Delay(100);
        }

        throw new TimeoutException($"IntakeRequest {intakeId} did not finish within {timeout}.");
    }

    private void SetupMlMock(string text, string labelName, double confidence, int labelId)
    {
        var responsePayload = new[]
        {
            new
            {
                text,
                label_id = labelId,
                label_name = labelName,
                is_confident = confidence >= 0.8,
                confidence,
                probabilities = new Dictionary<string, double> { [labelName] = confidence }
            }
        };

        _factory.MlServiceMock
            .Given(Request.Create().WithPath("/predict_batch").UsingPost())
            .RespondWith(Response.Create()
                .WithStatusCode(HttpStatusCode.OK)
                .WithBodyAsJson(responsePayload));
    }

    private sealed record AcceptedBatchDto(int TotalAccepted, string Status, List<Guid> IntakeIds);

    private sealed record AcceptedIntakeDto(Guid IntakeId, string Status);
    private sealed record IntakeStatusDto(Guid Id, string Status, string? Category, double? Confidence, Guid? OrderId, string? Error);

    private sealed record ManualIntakeReviewDto(Guid IntakeId, string Status, string Category);
}