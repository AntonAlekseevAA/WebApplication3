namespace OrderService.Domain
{
    public class IdempotencyKey
    {
        private IdempotencyKey() { }

        public IdempotencyKey(Guid id, Guid key, IdempotencyKeyStatus status, string requestHash, int? responseStatusCode, string? responseBody, DateTime? createdAt = null)
        {
            Id = id;
            Key = key;
            Status = status;
            RequestHash = requestHash;
            ResponseStatusCode = responseStatusCode;
            ResponseBody = responseBody;
            CreatedAt = createdAt;
        }

        public Guid Id { get; private set; }

        public Guid Key { get; private set; }

        public IdempotencyKeyStatus Status { get; private set; }

        public string RequestHash { get; private set; }

        public int? ResponseStatusCode { get; set; }

        public string? ResponseBody { get; set; }

        public DateTime? CreatedAt { get; private set; }

        public IdempotencyKeyStatus GetStatus() => Status;

        public void UpdateStatus(IdempotencyKeyStatus status)
        {
            Status = status;
        }

        public void UpdateResponse(int statusCode, string body, DateTime? createdAt = null)
        {
            ResponseStatusCode = statusCode;
            ResponseBody = body;
            CreatedAt = createdAt;
        }
    }
}