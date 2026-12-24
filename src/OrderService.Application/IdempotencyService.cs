using MediatR;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrderService.Contracts;
using OrderService.Domain;
using OrderService.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OrderService.Application
{
    public class IdempotencyService : IIdempotencyService
    {
        private readonly AppDbContext _dbContext;
        private readonly ISender _sender;

        public IdempotencyService(AppDbContext dbContext, ISender sender)
        {
            _dbContext = dbContext;
            _sender = sender;
        }

        public async Task<bool> IsRequestProcessedAsync(CreateOrderApiRequest request)
        {
            var requestHash = CalculateRequestHash(request);
            var existingKey = await _dbContext.IdempotencyKeys.FirstOrDefaultAsync(k => k.RequestHash == requestHash);
            return existingKey != null;
        }

        public async Task<IdempotencyRequestResult> TryProcessRequestAsync(CreateOrderApiRequest request, CancellationToken ct)
        {
            var requestHash = CalculateRequestHash(request);

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(ct);

            try
            {
                IdempotencyKey entity = new(
                        Guid.CreateVersion7(),
                        request.IdempotencyKey,
                        IdempotencyKeyStatus.Created,
                        requestHash,
                        null,
                        null,
                        DateTime.UtcNow);
                _dbContext.IdempotencyKeys.Add(entity);
                await _dbContext.SaveChangesAsync(ct);

                // Process the request
                var commandRequest = new CreateOrderRequest
                {
                    Category = request.Category,
                    IdempotencyKey = request.IdempotencyKey,
                    ProductId = request.ProductId,
                    Quantity = request.Quantity,
                    Text = request.Text,
                    UserId = request.UserId
                };
                var result = await _sender.Send(commandRequest, ct);

                var serializedResult = JsonSerializer.Serialize(result);

                // Save the result
                entity.ResponseStatusCode = 200;
                entity.ResponseBody = serializedResult;

                await _dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                return new IdempotencyRequestResult(200, serializedResult);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await transaction.RollbackAsync(ct);
                _dbContext.ChangeTracker.Clear();

                var existingKey = await _dbContext.IdempotencyKeys
                    .AsNoTracking()
                    .FirstOrDefaultAsync(k => k.Key == request.IdempotencyKey, ct);

                if (existingKey is null)
                {
                    // Редкий кейс: первый запрос упал и откатился ровно в момент проверки
                    return new IdempotencyRequestResult(409, string.Empty);
                }

                // Check if the request hash has changed
                if (existingKey.RequestHash != requestHash)
                {
                    // Request hash has changed, return 422 Unprocessable Entity
                    return new IdempotencyRequestResult(422, string.Empty);
                }

                if (existingKey.ResponseStatusCode.HasValue)
                {
                    return new IdempotencyRequestResult(
                        existingKey.ResponseStatusCode.Value,
                        existingKey.ResponseBody ?? string.Empty);
                }

                // 3. Если по какой-то причине запись есть, но ответ ещё не заполнен
                return new IdempotencyRequestResult(202, string.Empty);
            }
        }

        private string CalculateRequestHash(CreateOrderApiRequest request)
        {
            using (var sha256 = SHA256.Create())
            {
                var json = JsonSerializer.Serialize(request);
                var bytes = Encoding.UTF8.GetBytes(json);
                var hash = sha256.ComputeHash(bytes);
                return Convert.ToHexString(hash);
            }
        }
    }
}