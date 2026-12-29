namespace AuthService.Services;

public sealed class KeycloakDockerBackchannelHandler(string internalHost) : HttpClientHandler
{
    private readonly Uri _internalUri = new(internalHost);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not null &&
            request.RequestUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            request.RequestUri.Port == 8080)
        {
            var builder = new UriBuilder(request.RequestUri)
            {
                Scheme = _internalUri.Scheme,
                Host = _internalUri.Host,
                Port = _internalUri.Port
            };
            request.RequestUri = builder.Uri;
        }

        return base.SendAsync(request, cancellationToken);
    }
}