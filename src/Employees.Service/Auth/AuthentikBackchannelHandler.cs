namespace Employees.Service.Auth;

// Sends the service's own requests to Authentik (discovery, keys, token, userinfo) over the Docker
// network instead of through the browser address, which the container can't reach and whose private CA
// it doesn't trust. The X-Forwarded headers make Authentik answer as it does for the browser: one issuer
// and one set of endpoint URLs everywhere.
public class AuthentikBackchannelHandler(Uri browserOrigin, Uri backchannelOrigin) : DelegatingHandler(new HttpClientHandler())
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri
            && uri.Scheme == browserOrigin.Scheme
            && uri.Host == browserOrigin.Host
            && uri.Port == browserOrigin.Port)
        {
            request.RequestUri = new UriBuilder(uri)
            {
                Scheme = backchannelOrigin.Scheme,
                Host = backchannelOrigin.Host,
                Port = backchannelOrigin.Port,
            }.Uri;
            request.Headers.Add("X-Forwarded-Proto", browserOrigin.Scheme);
            request.Headers.Add("X-Forwarded-Host", browserOrigin.Authority);
        }
        return base.SendAsync(request, cancellationToken);
    }
}
