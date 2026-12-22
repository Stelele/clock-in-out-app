using DigitalOcean = Pulumi.DigitalOcean;

/// <summary>App Platform serves the prebuilt site from the build repo; it never builds anything itself.</summary>
public static class StaticSite
{
    public static DigitalOcean.App Create(string appRegion, string? siteDomain)
    {
        var spec = new DigitalOcean.Inputs.AppSpecArgs
        {
            Name = "clock-in-site",
            Region = appRegion,
            StaticSites =
            {
                new DigitalOcean.Inputs.AppSpecStaticSiteArgs
                {
                    Name = "site",
                    // The build repo is public, so DigitalOcean needs no link to a GitHub account.
                    // Nuxt is a client-side SPA: unknown routes must fall back to index.html.
                    Git = new DigitalOcean.Inputs.AppSpecStaticSiteGitArgs
                    {
                        RepoCloneUrl = "https://github.com/Stelele/clock-in-out-site-build.git",
                        Branch = "main",
                    },
                    OutputDir = "/",
                    CatchallDocument = "index.html",
                },
            },
        };

        if (siteDomain is not null)
        {
            spec.DomainNames.Add(new DigitalOcean.Inputs.AppSpecDomainNameArgs { Name = siteDomain, Type = "PRIMARY" });
            spec.DomainNames.Add(new DigitalOcean.Inputs.AppSpecDomainNameArgs { Name = $"www.{siteDomain}", Type = "ALIAS" });
        }

        return new DigitalOcean.App("clock-in-site", new() { Spec = spec });
    }
}
