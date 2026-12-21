using System.Collections.Immutable;
using System.Text.Json;
using Pulumi;
using Pulumi.Testing;

namespace Tests;

/// <summary>Echoes every input back as an output, plus the few outputs the stack reads from the cloud.</summary>
internal sealed class Mocks : IMocks
{
    public const string LiveUrl = "https://clock-in-site-abc.ondigitalocean.app";
    public const string AppUrn = "do:app:abc";

    public Task<(string? id, object state)> NewResourceAsync(MockResourceArgs args)
    {
        var outputs = ImmutableDictionary.CreateBuilder<string, object>();
        outputs.AddRange(args.Inputs);
        switch (args.Type)
        {
            case "digitalocean:index/app:App":
                outputs["liveUrl"] = LiveUrl;
                outputs["appUrn"] = AppUrn;
                break;
        }
        return Task.FromResult<(string?, object)>(("4242", outputs.ToImmutable()));
    }

    public Task<object> CallAsync(MockCallArgs args) => Task.FromResult<object>(args.Args);
}

internal static class Testing
{
    /// <summary>The non-secret and secret config a stack run reads from Pulumi config (ESC in prod).</summary>
    public static readonly Dictionary<string, string> Config = new()
    {
        ["clock-in-out-app:dropletHost"] = "165.232.33.196",
        ["clock-in-out-app:dropletUser"] = "root",
        ["clock-in-out-app:region"] = "lon",
        ["clock-in-out-app:deploySshPrivateKey"] = "-----BEGIN OPENSSH PRIVATE KEY-----TEST",
        ["clock-in-out-app:authSigningKey"] = "test-signing-material-0123456789abcdef0123456789abcdef",
        ["clock-in-out-app:headPassword"] = "head-test",
        ["clock-in-out-app:deputyPassword"] = "deputy-test",
    };

    /// <summary>The job env vars deploy.yml passes to the stack.</summary>
    public static readonly Dictionary<string, string> AppSecrets = new()
    {
        ["GHCR_USER"] = "stelele",
        ["GHCR_TOKEN"] = "ghs_test",
    };

    public const string Image =
        "ghcr.io/stelele/clock-in-api@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <param name="image">The digest CI published; null unsets the variable.</param>
    /// <param name="env">Env vars to change; a null value unset that var.</param>
    /// <param name="removeConfig">Config keys to remove so a missing secret can be tested.</param>
    public static async Task<ImmutableArray<Resource>> RunAsync(
        IDictionary<string, string>? overrides = null,
        string? image = Image,
        IDictionary<string, string?>? env = null,
        IEnumerable<string>? removeConfig = null)
    {
        await Gate.WaitAsync();
        try
        {
            var config = new Dictionary<string, string>(Config);
            foreach (var (k, v) in overrides ?? new Dictionary<string, string>())
                config[k] = v;
            foreach (var key in removeConfig ?? [])
                config.Remove(key);
            Environment.SetEnvironmentVariable("PULUMI_CONFIG", JsonSerializer.Serialize(config));
            Environment.SetEnvironmentVariable("CLOCKIN_IMAGE", image);
            foreach (var (k, v) in AppSecrets)
                Environment.SetEnvironmentVariable(k,
                    env is not null && env.TryGetValue(k, out var changed) ? changed : v);
            return await Deployment.TestAsync<ClockInStack>(
                new Mocks(),
                new TestOptions { IsPreview = false, ProjectName = "clock-in-out-app", StackName = "prod" });
        }
        finally
        {
            Gate.Release();
        }
    }

    public static Task<T> ValueOf<T>(Output<T> output)
    {
        var done = new TaskCompletionSource<T>();
        output.Apply(v => { done.SetResult(v); return v; });
        return done.Task;
    }

    /// <summary>Provider output lists come back as default (not empty) arrays when unset.</summary>
    public static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T>? items) =>
        items is { IsDefault: false } value ? value : [];

    public static T Named<T>(this ImmutableArray<Resource> resources, string name) where T : Resource =>
        resources.OfType<T>().Single(r => r.GetResourceName() == name);

    public static T Single<T>(this ImmutableArray<Resource> resources) where T : Resource =>
        resources.OfType<T>().Single();
}
