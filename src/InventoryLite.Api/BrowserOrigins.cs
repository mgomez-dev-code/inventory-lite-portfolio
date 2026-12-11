namespace InventoryLite.Api;

public static class BrowserOrigins
{
    public static string[] FromConfiguration(IConfiguration configuration, bool development)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != "https" && uri.Scheme != "http")
                || origin.Contains('*') || uri.UserInfo.Length != 0
                || !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
                throw new InvalidOperationException("Cors:AllowedOrigins must contain exact HTTP(S) origins without paths, trailing slashes, credentials, queries, fragments or wildcards.");
        }
        return development ? origins.Append("http://127.0.0.1:5173").Distinct(StringComparer.Ordinal).ToArray() : origins;
    }
}
