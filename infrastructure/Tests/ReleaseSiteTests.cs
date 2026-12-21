using System.Diagnostics;

namespace Tests;

public class ReleaseSiteTests
{
    [Fact]
    public async Task DeploymentGoesActive_Passes()
    {
        var (exit, output) = await Release("BUILDING", "DEPLOYING", "ACTIVE");

        Assert.Equal(0, exit);
        Assert.Contains("site is live", output);
    }

    [Fact]
    public async Task OneFailedPoll_KeepsWaiting()
    {
        var (exit, _) = await Release("BUILDING", "NETWORK_FAILURE", "ACTIVE");

        Assert.Equal(0, exit);
    }

    [Theory]
    [InlineData("ERROR")]
    [InlineData("CANCELED")]
    [InlineData("SUPERSEDED")]
    public async Task DeploymentDoesNotGoLive_FailsNamingThePhase(string phase)
    {
        var (exit, output) = await Release("BUILDING", phase);

        Assert.Equal(1, exit);
        Assert.Contains(phase, output);
    }

    [Fact]
    public async Task DeploymentNeverFinishes_Fails()
    {
        var (exit, output) = await Release("BUILDING");

        Assert.Equal(1, exit);
        Assert.Contains("still BUILDING", output);
    }

    /// <summary>Runs release-site.sh against a fake API that reports each phase in turn, then repeats the last.</summary>
    private static async Task<(int Exit, string Output)> Release(params string[] phases)
    {
        var bin = Directory.CreateTempSubdirectory("fake-bin");
        try
        {
            await File.WriteAllLinesAsync(Path.Combine(bin.FullName, "phases"), phases);
            await WriteTool(bin.FullName, "sleep", "exit 0");
            await WriteTool(bin.FullName, "curl", $$$"""
                cd '{{{bin.FullName}}}'
                case "$*" in
                  *"-X POST"*) phase=PENDING_BUILD ;;
                  *)
                    phase="$(head -n1 phases)"
                    [ "$(wc -l < phases)" -gt 1 ] && sed -i 1d phases ;;
                esac
                [ "$phase" = NETWORK_FAILURE ] && exit 28
                # Like the real API, other ids and phases come before the deployment's own.
                echo '{"links":{"id":"00000000-0000-0000-0000-000000000000"},"deployment":{"spec":{"id":"x","phase":"ERROR"},"id":"3aa4d20e-5527-4c00-b496-601fbd22520a","phase":"'"$phase"'"}}'
                """);

            var start = new ProcessStartInfo("bash", [Path.Combine(RepoRoot(), "infrastructure", "scripts", "release-site.sh")])
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            start.Environment["PATH"] = $"{bin.FullName}:{Environment.GetEnvironmentVariable("PATH")}";
            start.Environment["APP_ID"] = "app-id";
            start.Environment["DIGITALOCEAN_TOKEN"] = "token";
            using var process = Process.Start(start) ?? throw new InvalidOperationException("bash did not start");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, await stdout + await stderr);
        }
        finally
        {
            bin.Delete(recursive: true);
        }
    }

    private static async Task WriteTool(string bin, string name, string body)
    {
        var path = Path.Combine(bin, name);
        await File.WriteAllTextAsync(path, $"#!/usr/bin/env bash\n{body}\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "infrastructure", "Pulumi.yaml")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("infrastructure/Pulumi.yaml not found above the test output.");
    }
}
