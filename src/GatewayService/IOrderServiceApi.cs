using OrderService.Contracts;
using Refit;

namespace GatewayService
{
    public interface IOrderServiceApi
    {
        [Post("/orders")]
        Task<ApiResponse<OrderResponse>> CreateOrderAsync([Body] CreateOrderApiRequest request);
    }
}