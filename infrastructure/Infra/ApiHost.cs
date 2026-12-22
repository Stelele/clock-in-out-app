using System.Text.RegularExpressions;

/// <summary>The public hostname nginx and certbot serve the API on.</summary>
public static partial class ApiHost
{
    // The host is embedded in remote paths and shell commands: accept only a plain DNS name.
    [GeneratedRegex(@"^(?=.{1,253}$)([a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex DomainPattern();

    public static string For(string host, string? apiDomain)
    {
        var name = string.IsNullOrWhiteSpace(apiDomain) ? $"api.{host}.sslip.io" : apiDomain.Trim();
        if (!DomainPattern().IsMatch(name))
            throw new ArgumentException($"'{name}' is not a valid domain name.", nameof(apiDomain));
        return name;
    }
}
