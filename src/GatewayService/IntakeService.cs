using OrderService.Contracts;
using System.Net;
using WebApplication4;

namespace GatewayService
{
    public class IntakeService(
        BatchingClassifierService classifier,
        IOrderServiceApi orderServiceApi,
        ILogger<IntakeService> logger) : IIntakeService
    {
        private const double ConfidenceThreshold = 0.8;

        public async Task<IntakeItemResult> ProcessApprovedAsync(
            Guid idempotencyKey, string text, string category, CancellationToken ct)
        {
            return await CreateOrderInternalAsync(idempotencyKey, text, category, confidence: 1.0, ct);
        }

        public async Task<IntakeItemResult> ProcessSingleAsync(Guid idempotencyKey, string text, CancellationToken ct)
        {
            var classification = await classifier.ClassifyAsync(text, ct);

            // 1. Низкая уверенность -> на ручную проверку (до проверки категории!)
            if (classification.Confidence < ConfidenceThreshold)
            {
                logger.LogInformation(
                    "ManualReview (low confidence {Confidence:F2}): {Text}",
                    classification.Confidence,
                    text);

                return new IntakeItemResult(
                    text,
                    Status: "ManualReview",
                    Category: classification.LabelName,
                    Confidence: classification.Confidence,
                    OrderId: null);
            }

            // 2. Маршрутизация по категории
            switch (classification.LabelId)
            {
                case 0: // Task
                case 1: // Idea
                    return await CreateOrderInternalAsync(idempotencyKey, classification.Text, classification.LabelName, classification.Confidence, ct);

                case 2: // Spam / Noise
                    logger.LogInformation("Ignored spam/noise: {Text}", text);
                    return new IntakeItemResult(
                        text,
                        Status: "Ignored",
                        Category: classification.LabelName,
                        Confidence: classification.Confidence,
                        OrderId: null);

                default:
                    return new IntakeItemResult(
                        text,
                        Status: "Failed",
                        Category: classification.LabelName,
                        Confidence: classification.Confidence,
                        OrderId: null,
                        Error: $"Unknown LabelId: {classification.LabelId}");
            }
        }

        private async Task<IntakeItemResult> CreateOrderInternalAsync(
            Guid idempotencyKey, string text, string category, double confidence, CancellationToken ct)
        {
            var orderRequest = new CreateOrderApiRequest
            {
                Category = category,
                IdempotencyKey = idempotencyKey,
                ProductId = Guid.CreateVersion7(),
                Quantity = Random.Shared.Next(1, 100),
                Text = text,
                UserId = Guid.CreateVersion7()
            };

            var response = await orderServiceApi.CreateOrderAsync(orderRequest);

            if (response.StatusCode == HttpStatusCode.Accepted)
                throw new HttpRequestException("OrderService is still processing the request (202 Accepted). Will retry.");

            if (response.IsSuccessStatusCode)
            {
                if (response.Content is not { OrderId: var orderId } || orderId == Guid.Empty)
                    throw new HttpRequestException($"OrderService returned {(int)response.StatusCode} without valid OrderId.");

                return new IntakeItemResult(
                    text,
                    Status: "Created",
                    Category: category,
                    Confidence: confidence,
                    OrderId: orderId);
            }

            var statusCode = (int)response.StatusCode;
            logger.LogWarning("OrderService вернул статус {StatusCode} для текста: {Text}", statusCode, text);

            return new IntakeItemResult(
                text,
                Status: "Failed",
                Category: category,
                Confidence: confidence,
                OrderId: null,
                Error: $"OrderService returned {statusCode}");
        }
    }
}