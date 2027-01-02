using System.Net;
using System.Text.Json;

namespace GatewayService.IntegrationTests
{
    public class GatewayServiceTests : IClassFixture<GatewayWebApplicationFactory>, IAsyncLifetime
    {
        private readonly GatewayWebApplicationFactory _factory;

        public GatewayServiceTests(GatewayWebApplicationFactory factory) => _factory = factory;

        [Fact]
        public async Task DeleteIdempotencyKeys_WithoutRole_Returns401()
        {
            var client = _factory.CreateClient();

            var response = await client.DeleteAsync("/admin/idempotency/expired");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task DeleteIdempotencyKeys_WithSystemCleanupRole_Returns200()
        {
            var client = _factory.CreateClient().WithRole("SystemCleanup");

            var response = await client.DeleteAsync("/admin/idempotency/expired");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public async Task DeleteIdempotencyKeys_WithManagerRole_Returns401()
        {
            var client = _factory.CreateClient().WithRole("Manager");

            var response = await client.DeleteAsync("/admin/idempotency/expired");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task GetIntakeById_ShouldReturnsSubsetOfFields_WithAnonimousAccess()
        {
            var client = _factory.CreateClient();

            const string intakeId = "11111111-1111-1111-1111-111111111111";

            var response = await client.GetAsync($"/intake/{intakeId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var item = document.Deserialize<IntakeStatusResponse>(JsonSerializerOptions.Web);

            Assert.False(document.RootElement.TryGetProperty("category", out var category));
            Assert.False(document.RootElement.TryGetProperty("confidence", out var confidence));
            Assert.False(document.RootElement.TryGetProperty("error", out var error));
            Assert.Equal(intakeId, item?.Id.ToString());
            Assert.NotNull(item?.OrderId);
            Assert.NotEqual(Guid.Empty, item.OrderId);
        }

        [Theory]
        [InlineData("User")]
        [InlineData("Manager")]
        public async Task GetIntakeById_ShouldReturnsFullSetOfFields_WithAvailableRoles(string role)
        {
            var client = _factory.CreateClient().WithRole(role);

            const string intakeId = "11111111-1111-1111-1111-111111111111";

            var response = await client.GetAsync($"/intake/{intakeId}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var item = document.Deserialize<IntakeStatusResponse>(JsonSerializerOptions.Web);

            Assert.True(document.RootElement.TryGetProperty("category", out var category));
            Assert.True(document.RootElement.TryGetProperty("confidence", out var confidence));
            Assert.True(document.RootElement.TryGetProperty("error", out var error));
            Assert.Equal(intakeId, item?.Id.ToString());
            Assert.NotNull(item?.OrderId);
            Assert.NotEqual(Guid.Empty, item.OrderId);
        }

        [Fact]
        public async Task GetIntake_WithAnonimousAccess_ShouldReturns401()
        {
            var client = _factory.CreateClient();

            var response = await client.GetAsync("/intake");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task GetIntake_WithRoleUser_ShouldReturns403()
        {
            var client = _factory.CreateClient().WithRole("User");

            var response = await client.GetAsync("/intake");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task GetIntake_WithRoleManager_ShouldReturnsDataWith200()
        {
            var client = _factory.CreateClient().WithRole("Manager");

            const string intakeId = "11111111-1111-1111-1111-111111111111";

            var response = await client.GetAsync("/intake");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var item = document?.Deserialize<List<IntakeStatusResponse>>(JsonSerializerOptions.Web)?.Single();

            Assert.NotNull(item?.Category);
            Assert.NotNull(item.Confidence);
            Assert.True(document?.RootElement.EnumerateArray().Single().TryGetProperty("error", out var error));
            Assert.Equal(intakeId, item.Id.ToString());
            Assert.NotNull(item.OrderId);
            Assert.NotEqual(Guid.Empty, item.OrderId);
        }

        [Fact]
        public async Task IntakeResolve_WithAnonimousAccess_ShouldReturns401()
        {
            var client = _factory.CreateClient();

            const string intakeId = "11111111-1111-1111-1111-111111111111";
            var resolveRequest = new ResolveIntakeRequest(true, "Задача");

            var response = await client.PostAsJsonAsync($"/intake/{intakeId}/resolve", resolveRequest);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task IntakeResolve_WithRoleUser_ShouldReturns403()
        {
            var client = _factory.CreateClient().WithRole("User");

            const string intakeId = "11111111-1111-1111-1111-111111111111";
            var resolveRequest = new ResolveIntakeRequest(true, "Задача");

            var response = await client.PostAsJsonAsync($"/intake/{intakeId}/resolve", resolveRequest);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task IntakeResolve_WithRoleManager_ShouldReturns200()
        {
            var client = _factory.CreateClient().WithRole("Manager");

            const string category = "Задача";
            const string intakeId = "11111111-1111-1111-1111-111111111111";

            var resolveRequest = new ResolveIntakeRequest(true, category);

            var response = await client.PostAsJsonAsync($"/intake/{intakeId}/resolve", resolveRequest);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(intakeId, document.RootElement.GetProperty("intakeId").GetString());
            Assert.Equal(category, document.RootElement.GetProperty("category").GetString());
            Assert.Equal("PendingClassification", document.RootElement.GetProperty("status").GetString());
        }

        public async Task DisposeAsync()
        {
            await Task.CompletedTask;
        }

        public async Task InitializeAsync()
        {
            _factory.Se
        }
    }
}