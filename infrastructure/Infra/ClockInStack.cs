using System.Text.RegularExpressions;
using Pulumi;

/// <summary>Everything the clock-in pilot runs on. Output names are what the workflows and verify.sh read.</summary>
public sealed partial class ClockInStack : Stack
{
    [Output("apiBaseUrl")] public Output<string> ApiBaseUrl { get; set; } = null!;
    [Output("siteUrl")] public Output<string> SiteUrl { get; set; } = null!;
    [Output("siteAppId")] public Output<string> SiteAppId { get; set; } = null!;

    /// <summary>The rendered production <c>.env</c> handed to the deploy chain.</summary>
    internal Output<string> RenderedEnv { get; }

    /// <summary>Each remote deploy step mapped to the step it waits for.</summary>
    public IReadOnlyDictionary<string, string> DeployChain { get; }

    [GeneratedRegex("^ghcr\\.io/stelele/clock-in-api@sha256:[0-9a-f]{64}$")]
    private static partial Regex DigestImage();

    public ClockInStack()
    {
        var image = Environment.GetEnvironmentVariable("CLOCKIN_IMAGE")?.Trim() ?? "";
        if (!DigestImage().IsMatch(image))
            throw new InvalidOperationException(
                "CLOCKIN_IMAGE must be a digest reference (ghcr.io/stelele/clock-in-api@sha256:…); deploy.yml resolves it from the commit's tag.");

        var config = new Config("clock-in-out-app");
        var dropletHost = (config.Get("dropletHost") ?? "").Trim();
        if (dropletHost.Length == 0)
            throw new InvalidOperationException(
                "dropletHost is required: set clock-in-out-app:dropletHost in Pulumi.prod.yaml.");
        var dropletUser = Trimmed(config.Get("dropletUser")) ?? "root";
        var region = Trimmed(config.Get("region")) ?? "lon";
        var apiDomain = Trimmed(config.Get("apiDomain"));
        var siteDomain = Trimmed(config.Get("siteDomain"));

        // The ESC environment holds these as fn::secret; CreateSecret keeps them masked in state.
        var deploySshPrivateKey = Output.CreateSecret(config.Require("deploySshPrivateKey"));
        var authSigningKey = Output.CreateSecret(config.Require("authSigningKey"));
        var headPassword = Output.CreateSecret(config.Require("headPassword"));
        var deputyPassword = Output.CreateSecret(config.Require("deputyPassword"));

        // The ephemeral job token is an env var set by deploy.yml (GHCR_USER/GHCR_TOKEN).
        var ghcrUser = Setting("GHCR_USER");
        var ghcrReadToken = Output.CreateSecret(Setting("GHCR_TOKEN"));

        var site = StaticSite.Create(region, siteDomain);
        var host = Output.Create(ApiHost.For(dropletHost, apiDomain));

        ApiBaseUrl = host.Apply(h => $"https://{h}");
        SiteUrl = siteDomain is null ? site.LiveUrl : Output.Create($"https://{siteDomain}");
        SiteAppId = site.Id;

        RenderedEnv = Output.Tuple(authSigningKey, headPassword, deputyPassword).Apply(tuple =>
        {
            var (signingKey, head, deputy) = tuple;
            return EnvFile.Render(
            [
                new("ASPNETCORE_ENVIRONMENT", "Production"),
                new("ConnectionStrings__Default", "Data Source=/app/data/clockin.db"),
                new("Storage__UploadsDirectory", "/app/data/uploads"),
                new("Auth__Issuer", "ClockIn.Api"),
                new("Auth__Audience", "ClockIn.Api"),
                new("Auth__TokenLifetimeHours", "12"),
                new("Auth__SigningKey", signingKey),
                new("Auth__Admins__0__Username", "head"),
                new("Auth__Admins__0__Password", head),
                new("Auth__Admins__1__Username", "deputy"),
                new("Auth__Admins__1__Password", deputy),
            ]);
        });

        // The shared droplet is existing infrastructure; the chain only writes /opt/clock-in and the
        // clock-in-api vhost.
        DeployChain = Deploy.Create(new DeployInputs(
            DropletHost: Output.Create(dropletHost),
            DropletUser: dropletUser,
            Host: host,
            PrivateKey: deploySshPrivateKey,
            Image: image,
            GhcrUser: ghcrUser,
            GhcrReadToken: ghcrReadToken,
            EnvFile: RenderedEnv));
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// A value the workflow passes as an env var. The stack requires it so a missing secret
    /// fails the deploy before Pulumi plans anything.
    /// </summary>
    private static string Setting(string name)
    {
        var value = Environment.GetEnvironmentVariable(name)?.Trim() ?? "";
        if (value.Length == 0)
            throw new InvalidOperationException(
                $"{name} is not set: deploy.yml passes it from the workflow token, or export it for a local run.");
        return value;
    }
}
