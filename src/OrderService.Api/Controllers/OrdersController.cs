using MediatR;
using Microsoft.AspNetCore.Mvc;
using OrderService.Application;
using OrderService.Contracts;
using System.Text.Json;

namespace WebApplication3.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class OrdersController(IIdempotencyService idempotencyService, ILogger<OrdersController> logger) : ControllerBase
    {
        private static readonly string[] Summaries =
        [
            "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
        ];

        [HttpGet(Name = "GetWeatherForecast")]
        public IEnumerable<WeatherForecast> Get()
        {
            return Enumerable.Range(1, 5).Select(index => new WeatherForecast
            {
                Date = DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
                TemperatureC = Random.Shared.Next(-20, 55),
                Summary = Summaries[Random.Shared.Next(Summaries.Length)]
            })
            .ToArray();
        }

        [HttpPost]
        public async Task<ActionResult<OrderResponse>> Post([FromBody] CreateOrderApiRequest request, CancellationToken ct)
        {
            logger.LogInformation("Получен POST /orders: {Request}", request.ToString());
            logger.LogInformation("Activity ID в контроллере: {ActivityId}", System.Diagnostics.Activity.Current?.Id ?? "NULL");
            logger.LogInformation("Activity: Id={Id}, Source={Source}, Recorded={Recorded}",
                System.Diagnostics.Activity.Current?.Id,
                System.Diagnostics.Activity.Current?.Source.Name ?? "EMPTY",
                System.Diagnostics.Activity.Current?.Recorded);

            // Check if the request is already processed
            if (await idempotencyService.IsRequestProcessedAsync(request))
            {
                return StatusCode(202, "Request already processed");
            }

            // Process the request
            var result = await idempotencyService.TryProcessRequestAsync(request, ct);

            // Handle the result
            if (result.StatusCode != 200 && result.StatusCode != 201)
            {
                return StatusCode((int)result.StatusCode, result.ResponseBody);
            }

            // Log the result
            logger.LogInformation("Order processed: {Result}", result);

            var orderId = JsonSerializer.Deserialize<Guid>(result.ResponseBody);
            var response = new OrderResponse(orderId);
            return Created($"orders/{result}", response);
        }
    }
}