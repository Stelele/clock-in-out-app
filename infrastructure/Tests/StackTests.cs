using DigitalOcean = Pulumi.DigitalOcean;

namespace Tests;

public class StackTests
{
    [Fact]
    public async Task StaticSite_ServesBuildRepoWithoutBuild()
    {
        var spec = await Testing.ValueOf((await Testing.RunAsync()).Single<DigitalOcean.App>().Spec);

        var site = Assert.Single(Testing.OrEmpty(spec?.StaticSites));
        Assert.Null(site.Github);
        Assert.Equal("https://github.com/Stelele/clock-in-out-site-build.git", site.Git?.RepoCloneUrl);
        Assert.Equal("main", site.Git?.Branch);
        Assert.Equal("/", site.OutputDir);
        Assert.Equal("index.html", site.CatchallDocument);
        Assert.Null(site.ErrorDocument);
        Assert.Null(site.BuildCommand);
        Assert.Empty(Testing.OrEmpty(spec?.DomainNames));
    }

    [Fact]
    public async Task StaticSite_WithDomain_AddsPrimaryAndWww()
    {
        var spec = await Testing.ValueOf((await Testing.RunAsync(new Dictionary<string, string>
        {
            ["clock-in-out-app:siteDomain"] = "clock.school.example",
        })).Single<DigitalOcean.App>().Spec);

        Assert.Equal(
            [("clock.school.example", "PRIMARY"), ("www.clock.school.example", "ALIAS")],
            Testing.OrEmpty(spec?.DomainNames).Select(d => (d.Name, d.Type)));
    }

    [Fact]
    public async Task Outputs_NoDomain_UseSslipAndLiveUrl()
    {
        var stack = (await Testing.RunAsync()).Single<ClockInStack>();

        Assert.Equal("https://api.165.232.33.196.sslip.io", await Testing.ValueOf(stack.ApiBaseUrl));
        Assert.Equal(Mocks.LiveUrl, await Testing.ValueOf(stack.SiteUrl));
        Assert.NotEmpty(await Testing.ValueOf(stack.SiteAppId));
    }

    [Fact]
    public async Task DropletAndFirewallAreNotManaged()
    {
        var resources = await Testing.RunAsync();

        Assert.Empty(resources.OfType<DigitalOcean.Droplet>());
        Assert.Empty(resources.OfType<DigitalOcean.Firewall>());
        Assert.Empty(resources.OfType<DigitalOcean.ReservedIp>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ghcr.io/stelele/clock-in-api:latest")]
    public async Task MissingOrMutableImage_Throws(string? image) =>
        await Assert.ThrowsAnyAsync<Exception>(() => Testing.RunAsync(image: image));

    [Fact]
    public async Task MissingDropletHost_Throws() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Testing.RunAsync(
            new Dictionary<string, string> { ["clock-in-out-app:dropletHost"] = "  " }));

    [Theory]
    [InlineData("clock-in-out-app:deploySshPrivateKey")]
    [InlineData("clock-in-out-app:authSigningKey")]
    [InlineData("clock-in-out-app:headPassword")]
    [InlineData("clock-in-out-app:deputyPassword")]
    public async Task MissingConfigSecret_ThrowsNamingIt(string key)
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Testing.RunAsync(removeConfig: [key]));

        Assert.Contains(key, ex.ToString());
    }
}
