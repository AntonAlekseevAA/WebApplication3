namespace GatewayService.IntegrationTests
{

    public static class HttpClientExtensions
    {
        public static HttpClient WithRole(this HttpClient client, params string[] roles)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.RoleHeader,
                string.Join(",", roles));
            return client;
        }
    }
}