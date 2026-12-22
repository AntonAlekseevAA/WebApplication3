namespace WebApplication4
{
    public record BatchItem(string Text, TaskCompletionSource<ClassificationResult> Tcs);
}