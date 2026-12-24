namespace OrderService.Tests
{
    [CollectionDefinition("IntegrationTests")]
    public class IntegrationTestCollection : ICollectionFixture<TestWebApplicationFactory>
    {
    }
}