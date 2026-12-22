using System.Security.Cryptography;
using System.Text;
using Pulumi;
using Pulumi.Command.Remote;
using Pulumi.Command.Remote.Inputs;

/// <summary>Everything the droplet needs before and after the image changes.</summary>
public sealed record DeployInputs(
    Output<string> DropletHost,
    string DropletUser,
    Output<string> Host,
    Output<string> PrivateKey,
    string Image,
    string GhcrUser,
    Output<string> GhcrReadToken,
    Output<string> EnvFile);

/// <summary>
/// Puts the API on the shared droplet over SSH as one chain of remote commands, each depending on
/// the one before, so a failed step (certbot, a stale image) stops everything after it. The
/// droplet is existing infrastructure: every step touches only /opt/clock-in, the clock-in-api
/// vhost and loopback port 8082.
/// </summary>
public static class Deploy
{
    private const string AppDir = "/opt/clock-in";
    private const string VhostPath = "/etc/nginx/sites-available/clock-in-api";

    /// <summary>Returns each step's name mapped to the step it depends on.</summary>
    public static IReadOnlyDictionary<string, string> Create(DeployInputs inputs)
    {
        var connection = new ConnectionArgs
        {
            Host = inputs.DropletHost,
            User = inputs.DropletUser,
            PrivateKey = inputs.PrivateKey,
        };
        var envHash = inputs.EnvFile.Apply(Sha256);
        var loginNonce = inputs.GhcrReadToken.Apply(Sha256);
        var chain = new Chain();
        var infraDir = AppContext.BaseDirectory;
        // Every step reruns when the target host changes.
        Output<string>[] On(params Output<string>[] values) => [inputs.DropletHost, .. values];

        chain.Add("ghcr-login", previous => Run("ghcr-login", connection,
            $"docker login ghcr.io -u {Quote(inputs.GhcrUser)} --password-stdin", previous,
            stdin: inputs.GhcrReadToken, triggers: On(loginNonce)));

        chain.Add("write-env", previous => Run("write-env", connection,
            $"mkdir -p {AppDir} && umask 077 && cat > {AppDir}/.env", previous,
            stdin: Output.CreateSecret(inputs.EnvFile),
            triggers: On(envHash)));

        chain.Add("copy-compose", previous => new CopyToRemote("copy-compose", new()
        {
            Connection = connection,
            Source = new FileAsset(Path.Combine(infraDir, "docker-compose.yml")),
            RemotePath = $"{AppDir}/docker-compose.yml",
            Triggers = Triggers(On(Output.Create(Sha256(File.ReadAllText(Path.Combine(infraDir, "docker-compose.yml")))))),
        }, Options(previous)));

        chain.Add("copy-verify", previous => new CopyToRemote("copy-verify", new()
        {
            Connection = connection,
            Source = new FileAsset(Path.Combine(infraDir, "remote", "verify-image.sh")),
            RemotePath = $"{AppDir}/verify-image.sh",
            Triggers = Triggers(On(Output.Create(Sha256(File.ReadAllText(Path.Combine(infraDir, "remote", "verify-image.sh")))))),
        }, Options(previous)));

        chain.Add("compose-up", previous => Run("compose-up", connection,
            $"cd {AppDir} && export CLOCKIN_IMAGE={Quote(inputs.Image)} && docker compose pull -q && docker compose up -d && bash ./verify-image.sh \"$CLOCKIN_IMAGE\"",
            previous, triggers: On(Output.Create(inputs.Image), envHash)));

        chain.Add("vhost-http", previous => Run("vhost-http", connection,
            inputs.Host.Apply(host =>
                $"mkdir -p /var/www/certbot && if [ ! -f /etc/letsencrypt/live/{host}/fullchain.pem ]; then cat > {VhostPath} && ln -sf {VhostPath} /etc/nginx/sites-enabled/clock-in-api; fi; nginx -t && systemctl reload nginx"),
            previous, stdin: inputs.Host.Apply(host => NginxVhost.Render(host, withTls: false)), triggers: On(inputs.Host)));

        chain.Add("certbot", previous => Run("certbot", connection,
            inputs.Host.Apply(host =>
                $"certbot certonly --webroot -w /var/www/certbot -d {host} --non-interactive --agree-tos --register-unsafely-without-email --keep-until-expiring"),
            previous, triggers: On(inputs.Host)));

        var tlsVhost = inputs.Host.Apply(host => NginxVhost.Render(host, withTls: true));
        chain.Add("vhost-tls", previous => Run("vhost-tls", connection,
            $"cat > {VhostPath} && ln -sf {VhostPath} /etc/nginx/sites-enabled/clock-in-api && nginx -t && systemctl reload nginx",
            previous, stdin: tlsVhost, triggers: On(tlsVhost.Apply(Sha256))));

        chain.Add("smoke", previous => Run("smoke", connection,
            inputs.Host.Apply(host => $"curl -fsS --retry 5 --retry-delay 2 https://{host}/health"),
            previous, triggers: On(Output.Create(inputs.Image), envHash)));

        return chain.Predecessors;
    }

    private static Command Run(
        string name,
        ConnectionArgs connection,
        Input<string> create,
        Resource? previous,
        Input<string>? stdin = null,
        Output<string>[]? triggers = null) =>
        new(name, new CommandArgs
        {
            Connection = connection,
            Create = create,
            Stdin = stdin,
            Triggers = Triggers(triggers ?? []),
            // stdout/stderr can echo secrets (docker login, .env); keep them out of the logs.
            Logging = Logging.Stderr,
        }, Options(previous));

    private static CustomResourceOptions Options(Resource? previous) =>
        previous is null ? new() : new() { DependsOn = { previous } };

    /// <summary>A change to any value replaces the step, which reruns its command.</summary>
    private static InputList<object> Triggers(params Output<string>[] values)
    {
        var list = new InputList<object>();
        list.Add(values.Select(v => (Input<object>)v.Apply(x => (object)x)).ToArray());
        return list;
    }

    private static string Quote(string value) => $"'{value.Replace("'", @"'\''")}'";

    private static string Sha256(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed class Chain
    {
        private Resource? _last;
        private string _lastName = "";
        private readonly Dictionary<string, string> _predecessors = [];

        public IReadOnlyDictionary<string, string> Predecessors => _predecessors;

        public void Add(string name, Func<Resource?, Resource> step)
        {
            _last = step(_last);
            _predecessors[name] = _lastName;
            _lastName = name;
        }
    }
}
