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
