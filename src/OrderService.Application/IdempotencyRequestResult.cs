namespace OrderService.Application
{
    public class IdempotencyRequestResult
    {
        public int StatusCode { get; set; }
        public string ResponseBody { get; set; }

        public IdempotencyRequestResult(int statusCode, string responseBody)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
        }
    }
}