using OrderService.Contracts;

namespace OrderService.Application
{
    public interface IIdempotencyService
    {
        Task<bool> IsRequestProcessedAsync(CreateOrderApiRequest request);
        Task<IdempotencyRequestResult> TryProcessRequestAsync(CreateOrderApiRequest request, CancellationToken ct);
    }
}