using System.Diagnostics;
using System.Text.Json;
using Pulumi;
using Pulumi.Command.Remote;
using YamlDotNet.RepresentationModel;

namespace Tests;

public class DeployTests
{
    private static readonly string InfraDir = Path.Combine(FindRepoRoot(), "infrastructure");

    [Fact]
    public void Compose_PublishesApiOnLoopbackOnly()
    {
        var api = ComposeApi();

        Assert.Equal(["127.0.0.1:8082:8080"],
            ((YamlSequenceNode)api["ports"]).Children.Select(p => p.ToString()));
        Assert.Equal("${CLOCKIN_IMAGE:?set CLOCKIN_IMAGE}", api["image"].ToString());
    }

    [Fact]
    public void Compose_CapsMemoryAndNamesVolume()
    {
        var root = LoadCompose();
        var api = (YamlMappingNode)((YamlMappingNode)root["services"])["api"];

        Assert.Equal("256m", api["mem_limit"].ToString());
        Assert.Contains("clock-in-data:/app/data",
            ((YamlSequenceNode)api["volumes"]).Children.Select(v => v.ToString()));
        var volumes = (YamlMappingNode)root["volumes"];
        Assert.Equal("clock-in-data", ((YamlMappingNode)volumes["clock-in-data"])["name"].ToString());
    }

    [Fact]
    public async Task Chain_HasEveryStepInOrder()
    {
        var chain = (await Testing.RunAsync()).Single<ClockInStack>().DeployChain;

        Assert.Equal("", chain["ghcr-login"]);
        Assert.Equal("ghcr-login", chain["write-env"]);
        Assert.Equal("write-env", chain["copy-compose"]);
        Assert.Equal("copy-compose", chain["copy-verify"]);
        Assert.Equal("copy-verify", chain["compose-up"]);
        Assert.Equal("compose-up", chain["vhost-http"]);
        Assert.Equal("vhost-http", chain["certbot"]);
        Assert.Equal("certbot", chain["vhost-tls"]);
        Assert.Equal("vhost-tls", chain["smoke"]);
        Assert.Equal(9, chain.Count);
    }

    [Fact]
    public async Task WriteEnv_CreatesTheAppDirectory()
    {
        var command = await CreateCommand("write-env");

        Assert.Contains("mkdir -p /opt/clock-in", command);
        Assert.Contains("cat > /opt/clock-in/.env", command);
    }

    [Fact]
    public async Task VhostHttp_MakesCertbotWebrootAndOnlyWritesWithoutCert()
    {
        var command = await CreateCommand("vhost-http");

        Assert.Contains("mkdir -p /var/www/certbot", command);
        Assert.Contains("/etc/letsencrypt/live/", command);
        Assert.Contains("nginx -t && systemctl reload nginx", command);
    }

    [Fact]
    public async Task Smoke_UsesApiHealth() =>
        Assert.Contains("https://api.165.232.33.196.sslip.io/health", await CreateCommand("smoke"));

    [Fact]
    public async Task ComposeUp_PinsTheDigest()
    {
        var command = await CreateCommand("compose-up");

        Assert.Contains($"export CLOCKIN_IMAGE='{Testing.Image}'", command);
        Assert.Contains("docker compose pull -q", command);
    }

    [Fact]
    public async Task CertbotStep_FailureStopsChain()
    {
        var chain = (await Testing.RunAsync()).Single<ClockInStack>().DeployChain;

        Assert.Equal("certbot", chain["vhost-tls"]);
        Assert.Equal("vhost-http", chain["certbot"]);
        Assert.Equal("vhost-tls", chain["smoke"]);
    }

    [Fact]
    public async Task VerifyScript_SameDigest_Passes()
    {
        var (exit, _) = await RunVerify(running: Testing.Image, expected: Testing.Image);

        Assert.Equal(0, exit);
    }

    [Fact]
    public async Task VerifyScript_StaleImage_Fails()
    {
        var (exit, stderr) = await RunVerify(running: "ghcr.io/stelele/clock-in-api:latest", expected: Testing.Image);

        Assert.Equal(1, exit);
        Assert.Contains("stale image", stderr);
    }

    [Fact]
    public async Task VerifyScript_UnhealthyApi_Fails()
    {
        var (exit, stderr) = await RunVerify(running: Testing.Image, expected: Testing.Image, healthy: false);

        Assert.Equal(1, exit);
        Assert.Contains("did not answer /health", stderr);
    }

    [Fact]
    public async Task Env_CarriesProductionSettings()
    {
        var env = await RenderedEnv();

        Assert.Equal(
            [
                "ASPNETCORE_ENVIRONMENT='Production'",
                "ConnectionStrings__Default='Data Source=/app/data/clockin.db'",
                "Storage__UploadsDirectory='/app/data/uploads'",
                "Auth__Issuer='ClockIn.Api'",
                "Auth__Audience='ClockIn.Api'",
                "Auth__TokenLifetimeHours='12'",
                "Auth__SigningKey='test-signing-material-0123456789abcdef0123456789abcdef'",
                "Auth__Admins__0__Username='head'",
                "Auth__Admins__0__Password='head-test'",
                "Auth__Admins__1__Username='deputy'",
                "Auth__Admins__1__Password='deputy-test'",
                "",
            ],
            env);
    }

    [Fact]
    public async Task Smoke_RerunsWhenOnlyTheEnvChanges()
    {
        var before = await Triggers((await Testing.RunAsync()).Named<Command>("smoke"));
        var after = await Triggers((await Testing.RunAsync(new Dictionary<string, string>
        {
            ["clock-in-out-app:headPassword"] = "rotated-head",
        })).Named<Command>("smoke"));

        Assert.NotEqual(before, after);
    }

    [Fact]
    public async Task GhcrLogin_RerunsWhenTheTokenChanges()
    {
        var before = await Triggers((await Testing.RunAsync()).Named<Command>("ghcr-login"));
        var after = await Triggers((await Testing.RunAsync(
            env: new Dictionary<string, string?> { ["GHCR_TOKEN"] = "ghs_rotated" })
        ).Named<Command>("ghcr-login"));

        Assert.NotEqual(before, after);
    }

    [Fact]
    public async Task RemoteSteps_IncludeDropletHostInTriggers()
    {
        var resources = await Testing.RunAsync();
        var steps = resources.Where(r => r is Command or CopyToRemote).ToArray();

        Assert.Equal(9, steps.Length);
        foreach (var step in steps)
        {
            var triggers = step switch
            {
                Command command => await Triggers(command),
                CopyToRemote copy => await Triggers(copy),
                _ => throw new InvalidOperationException(step.GetType().Name),
            };
            Assert.Contains("165.232.33.196", triggers);
        }
    }

    private static async Task<string[]> RenderedEnv(IDictionary<string, string>? overrides = null) =>
        (await Testing.ValueOf((await Testing.RunAsync(overrides)).Named<Command>("write-env").Stdin) ?? "").Split('\n');

    private static async Task<string> CreateCommand(string name) =>
        await Testing.ValueOf((await Testing.RunAsync()).Named<Command>(name).Create) ?? "";

    private static async Task<string> Triggers(Resource resource) =>
        await Triggers(resource switch
        {
            Command command => command.Triggers,
            CopyToRemote copy => copy.Triggers,
            _ => throw new InvalidOperationException(resource.GetType().Name),
        });

    private static async Task<string> Triggers(InputList<object> triggers) =>
        await Testing.ValueOf(triggers.ToOutput().Apply(t => JsonSerializer.Serialize(t, t.GetType())));

    private static async Task<(int Exit, string Stderr)> RunVerify(string running, string expected, bool healthy = true)
    {
        var bin = Directory.CreateTempSubdirectory("fake-bin").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(bin, "docker"), $"""
                #!/usr/bin/env bash
                case "$1" in
                  compose) echo container-id ;;
                  inspect) echo '{running}' ;;
                esac
                """);
            await File.WriteAllTextAsync(Path.Combine(bin, "curl"), $"#!/usr/bin/env bash\nexit {(healthy ? 0 : 1)}\n");
            await File.WriteAllTextAsync(Path.Combine(bin, "sleep"), "#!/usr/bin/env bash\nexit 0\n");
            foreach (var tool in new[] { "docker", "curl", "sleep" })
                File.SetUnixFileMode(Path.Combine(bin, tool),
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var start = new ProcessStartInfo("bash", [Path.Combine(InfraDir, "remote", "verify-image.sh"), expected])
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            start.Environment["PATH"] = $"{bin}:/usr/bin:/bin";
            using var process = Process.Start(start) ?? throw new InvalidOperationException("bash did not start");
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, stderr);
        }
        finally
        {
            Directory.Delete(bin, recursive: true);
        }
    }

    private static YamlMappingNode ComposeApi() =>
        (YamlMappingNode)((YamlMappingNode)LoadCompose()["services"])["api"];

    private static YamlMappingNode LoadCompose()
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(File.ReadAllText(Path.Combine(InfraDir, "docker-compose.yml"))));
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "infrastructure", "Pulumi.yaml")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("infrastructure/Pulumi.yaml not found");
    }
}
