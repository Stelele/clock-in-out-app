using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Tests;

public class WorkflowTests
{
    private static readonly string Root = FindRepoRoot();
    private static readonly string Workflows = Path.Combine(Root, ".github", "workflows");

    [Fact]
    public void Ci_PublishNeedsAllGatesAndMainPushOnly()
    {
        var publish = Job("ci.yml", "publish");
        var needs = Values(publish["needs"]);

        Assert.Contains("backend", needs);
        Assert.Contains("frontend", needs);
        Assert.Contains("docker", needs);
        Assert.Contains("infra", needs);
        var condition = publish["if"].ToString();
        Assert.Contains("github.ref == 'refs/heads/main'", condition);
        Assert.Contains("github.event_name == 'push'", condition);
    }

    [Fact]
    public void Ci_DockerBuildsAndChecksHealth()
    {
        var steps = Steps("ci.yml", "docker");

        Assert.Contains("docker build", steps);
        Assert.Contains("/health", steps);
    }

    [Fact]
    public void Ci_InfraRunsTheInfraTests() =>
        Assert.Contains("dotnet test infrastructure/Tests/Tests.csproj", Steps("ci.yml", "infra"));

    [Fact]
    public void Ci_FrontendRunsLockfileTypecheckTestsAndGenerate()
    {
        var steps = Steps("ci.yml", "frontend");

        Assert.Contains("pnpm install --frozen-lockfile", steps);
        Assert.Contains("pnpm typecheck", steps);
        Assert.Contains("pnpm test", steps);
        Assert.Contains("pnpm generate", steps);
    }

    [Fact]
    public void Ci_AllJobsRunOnGitHubHostedRunners()
    {
        foreach (var job in AllJobs("ci.yml"))
            Assert.Equal("ubuntu-latest", job["runs-on"].ToString());

        foreach (var file in Directory.GetFiles(Workflows, "*.yml"))
            Assert.DoesNotContain("self-hosted", File.ReadAllText(file));
    }

    [Fact]
    public void OcrReview_UsesReusableWorkflow()
    {
        var review = Job("ocr-review.yml", "review");

        Assert.StartsWith("Stelele/ocr-review/.github/workflows/ocr-review.yml@", review["uses"].ToString());
        Assert.Equal("inherit", review["secrets"].ToString());
    }

    [Fact]
    public void Deploy_IgnoresCiRunsFromPullRequests()
    {
        var condition = Job("deploy.yml", "changes")["if"].ToString();

        Assert.Contains("github.event.workflow_run.event == 'push'", condition);
        Assert.Contains("github.event.workflow_run.conclusion == 'success'", condition);
    }

    [Fact]
    public void Deploy_AlwaysRunsBothJobs()
    {
        Assert.False(Job("deploy.yml", "backend").Children.ContainsKey(new YamlScalarNode("if")));
        Assert.False(Job("deploy.yml", "frontend").Children.ContainsKey(new YamlScalarNode("if")));
    }

    [Fact]
    public void Deploy_DispatchTakesTheCommitToRollBackTo()
    {
        var on = (YamlMappingNode)Document("deploy.yml")["on"];
        var inputs = (YamlMappingNode)((YamlMappingNode)on["workflow_dispatch"])["inputs"];

        Assert.True(inputs.Children.ContainsKey(new YamlScalarNode("sha")));
    }

    [Fact]
    public void Deploy_PassesPulumiTokenAndStack()
    {
        foreach (var name in new[] { "backend", "frontend" })
        {
            var env = Env(Job("deploy.yml", name));
            Assert.Equal("${{ secrets.PULUMI_ACCESS_TOKEN }}", env["PULUMI_ACCESS_TOKEN"]);
            Assert.Equal("${{ vars.PULUMI_STACK }}", env["PULUMI_STACK"]);
        }
        Assert.Equal("${{ vars.PULUMI_ENV }}", Env(Job("deploy.yml", "frontend"))["PULUMI_ENV"]);
    }

    [Fact]
    public void Deploy_UsesEscForFrontendSitePublishAndRelease()
    {
        var frontend = Job("deploy.yml", "frontend");
        var steps = StepsText(frontend);

        Assert.Equal(2, Regex.Matches(steps, Regex.Escape("pulumi env run \"$PULUMI_ENV\"")).Count);
        Assert.False(Env(frontend).ContainsKey("SITE_BUILD_DEPLOY_KEY"));
        Assert.False(Env(frontend).ContainsKey("DIGITALOCEAN_TOKEN"));
        foreach (var step in (YamlSequenceNode)frontend["steps"])
            if (((YamlMappingNode)step).Children.TryGetValue(new YamlScalarNode("env"), out var env))
            {
                var map = Env((YamlMappingNode)step);
                Assert.False(map.ContainsKey("SITE_BUILD_DEPLOY_KEY"));
                Assert.False(map.ContainsKey("DIGITALOCEAN_TOKEN"));
            }
    }

    [Fact]
    public void Preview_SkipsForksAndUnsetStackAndWatchesInfrastructure()
    {
        var preview = Job("infra-preview.yml", "preview");
        var condition = preview["if"].ToString();

        Assert.Contains("vars.PULUMI_STACK != ''", condition);
        Assert.Contains("github.event.pull_request.head.repo.full_name == github.repository", condition);
        var on = (YamlMappingNode)Document("infra-preview.yml")["on"];
        var paths = Values(((YamlMappingNode)on["pull_request"])["paths"]);
        Assert.Contains("infrastructure/**", paths);
    }

    [Fact]
    public void Preview_PreviewsWithTheBaseCommitImage()
    {
        var text = File.ReadAllText(Path.Combine(Workflows, "infra-preview.yml"));

        Assert.Contains("github.event.pull_request.base.sha", text);
        Assert.Contains(
            "ghcr.io/stelele/clock-in-api@sha256:0000000000000000000000000000000000000000000000000000000000000000",
            text);
    }

    [Fact]
    public void Workflow_SecretReferencesOnlyPulumiAccessToken()
    {
        foreach (var file in Directory.GetFiles(Workflows, "*.yml"))
        foreach (Match match in Regex.Matches(File.ReadAllText(file), @"secrets\.([A-Za-z0-9_]+)"))
            Assert.Equal("PULUMI_ACCESS_TOKEN", match.Groups[1].Value);
    }

    [Fact]
    public void Workflow_PinsThirdPartyActionsToACommit()
    {
        foreach (var file in new[] { "ci.yml", "deploy.yml", "infra-preview.yml" })
        foreach (var job in AllJobs(file))
        {
            if (job.Children.TryGetValue(new YamlScalarNode("uses"), out var jobUses))
                AssertPinned(jobUses.ToString(), file);
            foreach (var step in ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>())
                if (step.Children.TryGetValue(new YamlScalarNode("uses"), out var uses))
                    AssertPinned(uses.ToString(), file);
        }
    }

    private static void AssertPinned(string uses, string file)
    {
        if (uses.StartsWith("actions/", StringComparison.Ordinal))
            return;
        Assert.Matches("@[0-9a-f]{40}$", uses);
    }

    private static Dictionary<string, string> Env(YamlMappingNode job) =>
        job.Children.TryGetValue(new YamlScalarNode("env"), out var env)
            ? ((YamlMappingNode)env).Children.ToDictionary(
                pair => ((YamlScalarNode)pair.Key).Value!,
                pair => pair.Value.ToString())
            : [];

    private static string StepsText(YamlMappingNode job) =>
        string.Join('\n', ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>().Select(step =>
            step.Children.TryGetValue(new YamlScalarNode("run"), out var run) ? run.ToString() : ""));

    private static string Steps(string workflow, string job)
    {
        var steps = (YamlSequenceNode)Job(workflow, job)["steps"];
        return string.Join('\n', steps.Children.Cast<YamlMappingNode>().Select(step =>
            (step.Children.TryGetValue(new YamlScalarNode("run"), out var run) ? run.ToString() : "")
            + (step.Children.TryGetValue(new YamlScalarNode("with"), out var with) ? with.ToString() : "")));
    }

    private static IEnumerable<YamlMappingNode> AllJobs(string workflow) =>
        ((YamlMappingNode)Document(workflow)["jobs"]).Children.Values.Cast<YamlMappingNode>();

    private static YamlMappingNode Job(string workflow, string name) =>
        (YamlMappingNode)((YamlMappingNode)Document(workflow)["jobs"])[name];

    private static YamlMappingNode Document(string workflow)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(File.ReadAllText(Path.Combine(Workflows, workflow))));
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static string[] Values(YamlNode node) => node switch
    {
        YamlSequenceNode sequence => sequence.Children.Select(c => c.ToString()).ToArray(),
        _ => [node.ToString()],
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".github", "workflows")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(".github/workflows not found above the test output.");
    }
}
