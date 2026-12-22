using System.Text.Json.Serialization;
using Refit;

namespace WebApplication4
{
    public record ClassifyRequest(string Text);

    public record ClassificationResult(
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("label_id")] int LabelId,
        [property: JsonPropertyName("label_name")] string LabelName,
        [property: JsonPropertyName("is_confident")] bool IsConfident,
        [property: JsonPropertyName("confidence")] double Confidence,
        [property: JsonPropertyName("probabilities")] Dictionary<string, double> Probabilities);

    public record PythonBatchRequest([property: JsonPropertyName("texts")] List<string> Texts);

    public interface IMlServiceApi
    {
        [Post("/predict_batch")]
        Task<List<ClassificationResult>> PredictBatchAsync([Body] PythonBatchRequest request, CancellationToken ct = default);
    }
}