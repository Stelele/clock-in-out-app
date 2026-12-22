# Hosting & CI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Put the clock-in pilot in production on the existing shared droplet and DigitalOcean App Platform, with Pulumi owning the remote deploy chain and GitHub Actions testing every PR and shipping `main`.

**Architecture:** A C# Pulumi program in `infrastructure/` treats the shared droplet as existing infrastructure: it renders the API `.env`, copies `docker-compose.yml` and a verify script over SSH, pulls a digest-pinned image from GHCR, writes an nginx vhost, obtains a certificate with certbot, and smoke-tests `/health`. A second Pulumi resource serves the generated Nuxt SPA from the public `Stelele/clock-in-out-site-build` repo through App Platform, with `catchall_document: index.html` so client routes survive refresh.

**Tech Stack:** .NET 10 · Pulumi C# (`Pulumi`, `Pulumi.Command`, `Pulumi.DigitalOcean`) · Pulumi ESC · Docker Compose · nginx 1.24 + certbot on Ubuntu 24.04 · Nuxt 4 SPA/PWA built with pnpm · GitHub Actions on `ubuntu-latest` · GHCR.

**Spec:** `docs/superpowers/specs/2026-12-20-hosting-ci-design.md`

## Global Constraints

- **Do not manage the droplet.** `165.232.33.196` already runs RADIUSDesk, class-booking, nginx and WireGuard. Create no Droplet, Firewall, Reserved IP, SSH key or uptime-check resource.
- **Isolate the app on the shared box.** App directory `/opt/clock-in`, loopback port `127.0.0.1:8082`, compose service `api`, volume `clock-in-data`, vhost `/etc/nginx/sites-available/clock-in-api`.
- **Container cap:** `mem_limit: 256m` on a 1 GB droplet.
- **Persist both SQLite and photos:** `/app/data/clockin.db` and `/app/data/uploads` on the `clock-in-data` volume.
- **Image:** `ghcr.io/stelele/clock-in-api`; deploy by digest only, matching `^ghcr\.io/stelele/clock-in-api@sha256:[0-9a-f]{64}$`.
- **Secrets:** Pulumi ESC environment `<org>/clock-in-out-app/prod`; GitHub stores only `PULUMI_ACCESS_TOKEN` (plus the existing OCR secrets). No DigitalOcean token, deploy key, signing key or password in GitHub repository secrets.
- **Domains:** API host defaults to `api.165.232.33.196.sslip.io`; site defaults to the App Platform `*.ondigitalocean.app` URL. `apiDomain` and `siteDomain` are optional non-secret Pulumi config.
- **Certbot:** `certbot certonly --webroot -w /var/www/certbot`, never `certbot --nginx`; render the vhost twice (HTTP-only, then TLS) and run `nginx -t` before every reload.
- **nginx 1.24 compatibility:** use `listen 443 ssl http2;`, not the newer `http2 on;` directive.
- **Frontend:** Nuxt `ssr: false`; build with `NUXT_PUBLIC_API_BASE_URL` set at generate time; App Platform static site uses `catchall_document: index.html`.
- **CI runners:** GitHub-hosted `ubuntu-latest` (public repo); all third-party actions pinned to a 40-character commit SHA.
- **Branch:** implement on `feature/hosting-ci`; open a PR with `Closes #2`; never push or merge to `main` directly.

## Review Focus

1. **Shared-droplet isolation** — a deploy must touch only `/opt/clock-in`, the `clock-in-api` vhost and loopback `8082`; a mistake here can take down RADIUSDesk or class-booking.
2. **Secret handling** — no secret value may appear in GitHub logs, Pulumi state, the runbook or `.env` error text; the only GitHub repository secret used by workflows is `PULUMI_ACCESS_TOKEN`.
3. **Deploy gating and rollback** — an image is deployable only after every CI gate passes, a PR's CI run must never deploy, and a rollback accepts only a full SHA that is an ancestor of `main` with green CI.
4. **SPA refresh routing and API URL** — a direct visit to `/dashboard`, `/sheet` or `/import` must return `index.html`, and the generated PWA must call the deployed API rather than `localhost:5080`.
5. **Certificate/vhost order** — the HTTP-only vhost must pass `nginx -t` before a certificate exists; certbot must use `/var/www/certbot`; the final vhost must use the Ubuntu 24.04 nginx syntax.

Each of these has a test or verification step in the task that owns the behaviour.

## File Structure

```
clock-in-out-app/
├── backend/
│   ├── Dockerfile                         # NEW: SDK publish → ASP.NET runtime
│   └── .dockerignore                      # NEW: keep bin/obj/data/tests out of the image
├── frontend/                              # unchanged; CI generates the site with pnpm
├── infrastructure/
│   ├── Pulumi.yaml                        # project clock-in-out-app, runtime dotnet, main Infra/
│   ├── Pulumi.prod.yaml                   # ESC import + non-secret config
│   ├── Infrastructure.slnx                # Infra + Tests
│   ├── .gitignore                         # bin/ obj/
│   ├── docker-compose.yml                 # digest image, .env, loopback 8082, volume, 256m cap
│   ├── Infra/
│   │   ├── Infra.csproj
│   │   ├── Program.cs                     # Deployment.RunAsync<ClockInStack>()
│   │   ├── ApiHost.cs                     # sslip.io default, domain validation
│   │   ├── NginxVhost.cs                  # HTTP-only and TLS vhost renderers
│   │   ├── EnvFile.cs                     # compose-safe .env renderer
│   │   ├── StaticSite.cs                  # App Platform static site
│   │   ├── Deploy.cs                      # SSH command chain
│   │   └── ClockInStack.cs                # config, outputs, env, DeployChain
│   ├── Tests/
│   │   ├── Tests.csproj
│   │   ├── Mocks.cs                       # Pulumi mocks + test config/secrets
│   │   ├── RendererTests.cs
│   │   ├── StackTests.cs
│   │   ├── DeployTests.cs
│   │   ├── ReleaseSiteTests.cs
│   │   └── WorkflowTests.cs
│   ├── remote/
│   │   └── verify-image.sh                # running digest + /health
│   └── scripts/
│       ├── lib.sh                         # repo/stack/ESC names
│       ├── bootstrap.sh                   # first-time setup, rerunnable
│       ├── verify.sh                      # prerequisites and post-deploy checks
│       ├── resolve-image.sh               # tag → digest
│       ├── publish-site.sh                # generate → build repo
│       └── release-site.sh                # App Platform deployment + poll
├── docs/operations/
│   └── deploy.md                          # NEW: first deploy, rollback, domain, secrets
└── .github/workflows/
    ├── ci.yml
    ├── infra-preview.yml
    ├── deploy.yml
    └── ocr-review.yml
```

---

### Task 1: Containerize the API

**Files:**
- Create: `backend/Dockerfile`
- Create: `backend/.dockerignore`

**Interfaces:**
- Produces: an image that listens on `http://+:8080`, runs as `ClockIn.Api.dll`, keeps writable state under `/app/data`, and answers `GET /health` with `{"status":"ok"}`.

- [ ] **Step 1: Write the Dockerfile**

Use the .NET 10 SDK image for publish and the ASP.NET runtime image for the final stage:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish ClockIn.Api -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir -p /app/data
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production
VOLUME /app/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClockIn.Api.dll"]
```

- [ ] **Step 2: Write `.dockerignore`**

```text
**/bin/
**/obj/
**/data/
**/*.db
**/*.db-shm
**/*.db-wal
ClockIn.Api.Tests/
.env*
```

- [ ] **Step 3: Build the image**

Run: `docker build -t clock-in-api:ci backend`
Expected: build succeeds and the final image is `clock-in-api:ci`.

- [ ] **Step 4: Prove the container answers the health endpoint**

```bash
CONTAINER="clock-in-api-plan-$RANDOM"
docker run -d --name "$CONTAINER" -p 127.0.0.1::8080 \
  -e 'ConnectionStrings__Default=Data Source=/app/data/clockin.db' \
  -e 'Storage__UploadsDirectory=/app/data/uploads' \
  clock-in-api:ci
port="$(docker port "$CONTAINER" 8080/tcp | head -n1 | cut -d: -f2)"
for attempt in $(seq 1 30); do
  if curl -fsS "http://127.0.0.1:${port}/health" | grep -q '"status":"ok"'; then
    echo healthy
    docker rm -f "$CONTAINER" >/dev/null
    exit 0
  fi
  sleep 2
done
docker logs "$CONTAINER"
docker rm -f "$CONTAINER" >/dev/null
exit 1
```

Expected: `healthy`.

- [ ] **Step 5: Commit**

```bash
git add backend/Dockerfile backend/.dockerignore
git commit -m "build(backend): containerize the API"
```

### Task 2: Scaffold Pulumi and the pure renderers

**Files:**
- Create: `infrastructure/Pulumi.yaml`
- Create: `infrastructure/Pulumi.prod.yaml`
- Create: `infrastructure/Infrastructure.slnx`
- Create: `infrastructure/.gitignore`
- Create: `infrastructure/Infra/Infra.csproj`
- Create: `infrastructure/Infra/Program.cs`
- Create: `infrastructure/Infra/ClockInStack.cs` (minimal stack, extended in Task 3)
- Create: `infrastructure/Infra/ApiHost.cs`
- Create: `infrastructure/Infra/NginxVhost.cs`
- Create: `infrastructure/Infra/EnvFile.cs`
- Create: `infrastructure/Tests/Tests.csproj`
- Create: `infrastructure/Tests/Mocks.cs`
- Create: `infrastructure/Tests/RendererTests.cs`

**Interfaces:**
- Consumes: nothing from earlier tasks.
- Produces:
  - `public static string ApiHost.For(string host, string? apiDomain)`
  - `public static string NginxVhost.Render(string apiDomain, bool withTls)`
  - `public static string EnvFile.Render(IReadOnlyList<KeyValuePair<string, string>> entries)`
  - `public sealed class ClockInStack : Stack` (empty in this task; Task 3 adds outputs and resources)
  - Pulumi project name `clock-in-out-app`, stack file `Pulumi.prod.yaml`, solution `Infrastructure.slnx`.

- [ ] **Step 1: Write the failing renderer tests**

Add `RendererTests.cs` with these tests and exact assertions:

```csharp
[Fact] public void ApiHost_NoDomain_UsesSslip() =>
    Assert.Equal("api.165.232.33.196.sslip.io", ApiHost.For("165.232.33.196", null));

[Fact] public void ApiHost_Domain_Wins() =>
    Assert.Equal("api.school.example", ApiHost.For("165.232.33.196", "api.school.example"));

[Fact] public void ApiHost_RejectsInjection() =>
    Assert.Throws<ArgumentException>(() => ApiHost.For("1.2.3.4", "x; rm -rf /"));

[Fact] public void EnvFile_EscapesDollarAndQuotes() =>
    Assert.Contains("Auth__SigningKey='k$HOME\\'x'",
        EnvFile.Render([new("Auth__SigningKey", "k$HOME'x")]).Split('\n'));

[Theory]
[InlineData("ends with a backslash\\")]
[InlineData("has an escaped \\' quote")]
public void EnvFile_RejectsValuesComposeCannotQuote(string value)
{
    var ex = Assert.Throws<ArgumentException>(() => EnvFile.Render([new("Auth__SigningKey", value)]));
    Assert.Contains("Auth__SigningKey", ex.Message);
    Assert.DoesNotContain(value, ex.Message);
}

[Fact] public void EnvFile_RejectsNewlineNamingKey() =>
    Assert.Contains("Auth__SigningKey", Assert.Throws<ArgumentException>(() =>
        EnvFile.Render([new("Auth__SigningKey", "top\nsecret")])).Message);

[Fact] public void EnvFile_RejectsInvalidKey() =>
    Assert.Throws<ArgumentException>(() => EnvFile.Render([new("BAD KEY", "v")]));

[Fact] public void Vhost_WithoutCert_HasNoSslDirectives()
{
    var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: false);
    Assert.DoesNotContain("ssl_certificate", vhost);
    Assert.DoesNotContain("listen 443", vhost);
    Assert.Contains("root /var/www/certbot;", vhost);
}

[Fact] public void Vhost_WithCert_ProxiesToLoopback8082()
{
    var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: true);
    Assert.Contains("proxy_pass http://127.0.0.1:8082;", vhost);
    Assert.Contains("client_max_body_size 8m;", vhost);
    Assert.Contains("return 301 https://", vhost);
    Assert.Contains("ssl_certificate /etc/letsencrypt/live/api.165.232.33.196.sslip.io/fullchain.pem;", vhost);
}

[Fact] public void Vhost_WithCert_EnablesHttp2TheWayUbuntu2404NginxAccepts()
{
    var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: true);
    Assert.Contains("listen 443 ssl http2;", vhost);
    Assert.Contains("listen [::]:443 ssl http2;", vhost);
    Assert.DoesNotContain("http2 on;", vhost);
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: FAIL — the projects and renderer types do not exist yet.

- [ ] **Step 3: Create the project and stack files**

`infrastructure/Pulumi.yaml`:

```yaml
name: clock-in-out-app
runtime: dotnet
main: Infra/
description: Clock-in/out API on the shared droplet and App Platform static site
```

`infrastructure/Pulumi.prod.yaml`:

```yaml
# Non-secret config only. Secrets come from the ESC environment; bootstrap.sh seeds it.
environment:
  - clock-in-out-app/prod
config:
  clock-in-out-app:dropletHost: 165.232.33.196
  clock-in-out-app:dropletUser: root
  clock-in-out-app:region: lon
```

`infrastructure/Infrastructure.slnx`:

```xml
<Solution>
  <Project Path="Infra/Infra.csproj" />
  <Project Path="Tests/Tests.csproj" />
</Solution>
```

`infrastructure/.gitignore`:

```text
bin/
obj/
```

`Infra/Infra.csproj` references `Pulumi` 3.121.0, `Pulumi.Command` 1.3.0 and `Pulumi.DigitalOcean` 4.86.0. Do not add the `docker-compose.yml` / `verify-image.sh` copy items yet; Task 4 adds them when those files exist. `Tests/Tests.csproj` mirrors the backend test project (xUnit 2.9.3, `Microsoft.NET.Test.Sdk` 17.14.1, `xunit.runner.visualstudio` 3.1.4, `YamlDotNet` 18.1.0) and references `../Infra/Infra.csproj`. `Infra/Program.cs` is exactly `return await Pulumi.Deployment.RunAsync<ClockInStack>();`. `Infra/ClockInStack.cs` starts as `public sealed class ClockInStack : Stack { }` so the project compiles; Task 3 replaces it.

- [ ] **Step 4: Implement the renderers**

`ApiHost.For` returns `api.{host}.sslip.io` when `apiDomain` is null or whitespace; otherwise it trims `apiDomain`. Validate the result with the same strict domain regex used by falalo (`^(?=.{1,253}$)([a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$`) and throw `ArgumentException` on failure.

`NginxVhost.Render` emits an HTTP server block on port 80 with `server_name {apiDomain}`, an ACME location rooted at `/var/www/certbot`, and `return 404;` when `withTls` is false or `return 301 https://$host$request_uri;` when true. When `withTls` is true it appends the TLS block: `listen 443 ssl http2;`, `listen [::]:443 ssl http2;`, cert/key paths under `/etc/letsencrypt/live/{apiDomain}/`, `client_max_body_size 8m;`, and `proxy_pass http://127.0.0.1:8082;` with `Host`, `X-Forwarded-For` and `X-Forwarded-Proto` headers.

`EnvFile.Render` uses the falalo implementation: validate keys with `^[A-Za-z_][A-Za-z0-9_]*$`; reject values containing `\n` or `\r`; reject values ending in `\` or containing `\'`; render each entry as `KEY='value'` with `'` escaped as `\'`; never include the value in an exception message.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: PASS.

- [ ] **Step 6: Build the infra solution**

Run: `dotnet build infrastructure/Infrastructure.slnx -c Release`
Expected: success, no warnings.

- [ ] **Step 7: Commit**

```bash
git add infrastructure
git commit -m "feat(infra): scaffold Pulumi and render API host, vhost and env"
```

### Task 3: Stack resources, config and the droplet `.env`

**Files:**
- Create: `infrastructure/Infra/StaticSite.cs`
- Create: `infrastructure/Infra/ClockInStack.cs`
- Modify: `infrastructure/Tests/Mocks.cs`
- Create: `infrastructure/Tests/StackTests.cs`

**Interfaces:**
- Consumes: `ApiHost.For`, `EnvFile.Render`.
- Produces:
  - `public sealed partial class ClockInStack : Stack` with `[Output("apiBaseUrl")]`, `[Output("siteUrl")]`, `[Output("siteAppId")]`, and `public IReadOnlyDictionary<string, string> DeployChain { get; }`.
  - `public static DigitalOcean.App StaticSite.Create(string appRegion, string? siteDomain)`.
  - Config keys: `dropletHost` (required), `dropletUser` (default `root`), `region` (default `lon`), optional `apiDomain`/`siteDomain`, secrets `deploySshPrivateKey`, `authSigningKey`, `headPassword`, `deputyPassword`.
  - Environment inputs `GHCR_USER` and `GHCR_TOKEN` (both required for a stack run).

- [ ] **Step 1: Extend the test mocks**

`Mocks` returns `liveUrl = "https://clock-in-site-abc.ondigitalocean.app"` and `appUrn = "do:app:abc"` for `digitalocean:index/app:App`; every other input is echoed back and the id is `"4242"`. `Testing.Config` is a mutable base dictionary containing:

```text
clock-in-out-app:dropletHost             165.232.33.196
clock-in-out-app:dropletUser             root
clock-in-out-app:region                  lon
clock-in-out-app:deploySshPrivateKey     -----BEGIN OPENSSH PRIVATE KEY-----TEST
clock-in-out-app:authSigningKey          test-signing-material-0123456789abcdef0123456789abcdef
clock-in-out-app:headPassword            head-test
clock-in-out-app:deputyPassword          deputy-test
```

`Testing.AppSecrets` contains `GHCR_USER=stelele` and `GHCR_TOKEN=ghs_test`. `Testing.Image` is `ghcr.io/stelele/clock-in-api@sha256:` followed by 64 hex characters. `Testing.RunAsync` accepts optional config overrides, an optional image, optional env overrides, and an optional list of config keys to remove, because a missing secret must be testable. It serialises the config dictionary into `PULUMI_CONFIG` and runs `Deployment.TestAsync<ClockInStack>` with `ProjectName = "clock-in-out-app"` and `StackName = "prod"`.

- [ ] **Step 2: Write the failing stack tests**

Add `StackTests.cs`:

```csharp
[Fact] public async Task StaticSite_ServesBuildRepoWithoutBuild()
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

[Fact] public async Task StaticSite_WithDomain_AddsPrimaryAndWww()
{
    var spec = await Testing.ValueOf((await Testing.RunAsync(new Dictionary<string, string>
    {
        ["clock-in-out-app:siteDomain"] = "clock.school.example",
    })).Single<DigitalOcean.App>().Spec);
    Assert.Equal(
        [("clock.school.example", "PRIMARY"), ("www.clock.school.example", "ALIAS")],
        Testing.OrEmpty(spec?.DomainNames).Select(d => (d.Name, d.Type)));
}

[Fact] public async Task Outputs_NoDomain_UseSslipAndLiveUrl()
{
    var stack = (await Testing.RunAsync()).Single<ClockInStack>();
    Assert.Equal("https://api.165.232.33.196.sslip.io", await Testing.ValueOf(stack.ApiBaseUrl));
    Assert.Equal(Mocks.LiveUrl, await Testing.ValueOf(stack.SiteUrl));
    Assert.NotEmpty(await Testing.ValueOf(stack.SiteAppId));
}

[Fact] public async Task DropletAndFirewallAreNotManaged()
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

[Fact] public async Task MissingDropletHost_Throws() =>
    await Assert.ThrowsAnyAsync<Exception>(() => Testing.RunAsync(
        new Dictionary<string, string> { ["clock-in-out-app:dropletHost"] = "  " }));

[Theory]
[InlineData("clock-in-out-app:deploySshPrivateKey")]
[InlineData("clock-in-out-app:authSigningKey")]
[InlineData("clock-in-out-app:headPassword")]
[InlineData("clock-in-out-app:deputyPassword")]
public async Task MissingConfigSecret_ThrowsNamingIt(string key)
{
    var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
        Testing.RunAsync(removeConfig: [key]));
    Assert.Contains(key, ex.ToString());
}
```

Add the deploy-trigger tests to `DeployTests.cs` in Task 4 (they need the command names that task defines).

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: FAIL — `ClockInStack`, `StaticSite` and the deploy chain do not exist.

- [ ] **Step 4: Implement `StaticSite.Create`**

Create an App Platform app named `clock-in-site` with one static site named `site`:

- `RepoCloneUrl = "https://github.com/Stelele/clock-in-out-site-build.git"`
- `Branch = "main"`
- `OutputDir = "/"`
- `CatchallDocument = "index.html"`
- no `Github` source and no build command

When `siteDomain` is non-empty, add a `PRIMARY` domain for it and an `ALIAS` domain for `www.{siteDomain}`.

- [ ] **Step 5: Implement `ClockInStack`**

Read `CLOCKIN_IMAGE` from the environment and reject anything that is not a digest reference. Read `Config("clock-in-out-app")`; require a non-blank `dropletHost`; default `dropletUser` to `root` and `region` to `lon`. Read the four secrets with `config.Require(key)` and wrap each in `Output.CreateSecret(...)` so they are masked in state; a missing key throws naming the key. Read `GHCR_USER` with the same `Setting` helper as falalo and `GHCR_TOKEN` as a secret output.

Set, mirroring falalo's `FalaloStack` and normalising a blank `siteDomain` to null before `StaticSite.Create`:

```csharp
ApiBaseUrl = host.Apply(h => $"https://{h}");
SiteUrl = siteDomain is null ? site.LiveUrl : Output.Create($"https://{siteDomain}");
SiteAppId = site.Id;
```

The `RenderedEnv()` helper in the tests is falalo's:

```csharp
private static async Task<string[]> RenderedEnv(IDictionary<string, string>? overrides = null) =>
    (await Testing.ValueOf((await Testing.RunAsync(overrides)).Named<Command>("write-env").Stdin) ?? "").Split('\n');
```

(`using Pulumi.Command.Remote;` and a `Testing.Named<T>` extension, copied with the rest of `Mocks.cs`.)

Build the `.env` from exactly these entries, in this order:

```text
ASPNETCORE_ENVIRONMENT=Production
ConnectionStrings__Default=Data Source=/app/data/clockin.db
Storage__UploadsDirectory=/app/data/uploads
Auth__Issuer=ClockIn.Api
Auth__Audience=ClockIn.Api
Auth__TokenLifetimeHours=12
Auth__SigningKey=<authSigningKey>
Auth__Admins__0__Username=head
Auth__Admins__0__Password=<headPassword>
Auth__Admins__1__Username=deputy
Auth__Admins__1__Password=<deputyPassword>
```

Render it with `EnvFile.Render` into an `Output<string>` (for example `var renderedEnv = ...Append(EnvFile.Render(...))` or `Async` over the secret outputs) and keep it as a local, or a `private` field, for Task 4. Do not create a Droplet, Firewall, Reserved IP, SSH key or uptime check. Set `DeployChain = new Dictionary<string, string>()` for now so the project compiles and the tests pass; Task 4 replaces that assignment with `Deploy.Create(...)`.

- [ ] **Step 6: Run the stack tests to verify they pass**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: PASS for every test in `StackTests.cs` and `RendererTests.cs`. (The env-content and trigger tests belong to Task 4, where the `write-env` command exists.)

- [ ] **Step 7: Commit**

```bash
git add infrastructure
git commit -m "feat(infra): model the App Platform site and production env"
```

### Task 4: Remote deploy chain

**Files:**
- Create: `infrastructure/Infra/Deploy.cs`
- Create: `infrastructure/docker-compose.yml`
- Create: `infrastructure/remote/verify-image.sh`
- Create: `infrastructure/Tests/DeployTests.cs`
- Modify: `infrastructure/Infra/ClockInStack.cs` to call `Deploy.Create`
- Modify: `infrastructure/Infra/Infra.csproj` to copy `docker-compose.yml` and `remote/verify-image.sh` to the build output

**Interfaces:**
- Consumes: `NginxVhost.Render`, `EnvFile.Render`, `ClockInStack` secrets.
- Produces:
  - `public sealed record DeployInputs(Output<string> DropletHost, string DropletUser, Output<string> Host, Output<string> PrivateKey, string Image, string GhcrUser, Output<string> GhcrReadToken, Output<string> EnvFile);`
  - `public static IReadOnlyDictionary<string, string> Deploy.Create(DeployInputs inputs);`
  - Step names in order: `ghcr-login`, `write-env`, `copy-compose`, `copy-verify`, `compose-up`, `vhost-http`, `certbot`, `vhost-tls`, `smoke`.

- [ ] **Step 1: Write the failing compose and chain tests**

Add `DeployTests.cs` with assertions for:

- `Compose_PublishesApiOnLoopbackOnly`: `ports == ["127.0.0.1:8082:8080"]`; `image == "${CLOCKIN_IMAGE:?set CLOCKIN_IMAGE}"`.
- `Compose_CapsMemoryAndNamesVolume`: `mem_limit == "256m"`; volume list contains `clock-in-data:/app/data`; top-level volume name is `clock-in-data`.
- `Chain_HasEveryStepInOrder`: for each pair, the predecessor map matches the order above; `ghcr-login` has predecessor `""`.
- `WriteEnv_CreatesTheAppDirectory`: the `write-env` create command contains `mkdir -p /opt/clock-in` and `cat > /opt/clock-in/.env`.
- `VhostHttp_MakesCertbotWebrootAndOnlyWritesWithoutCert`: command contains `mkdir -p /var/www/certbot`, `/etc/letsencrypt/live/`, and `nginx -t && systemctl reload nginx`.
- `Smoke_UsesApiHealth`: command contains `https://api.165.232.33.196.sslip.io/health`.
- `ComposeUp_PinsTheDigest`: command contains `export CLOCKIN_IMAGE='` followed by the test digest and `docker compose pull -q`.
- `CertbotStep_FailureStopsChain`: `vhost-tls` depends on `certbot`; `certbot` depends on `vhost-http`; `smoke` depends on `vhost-tls`.
- `VerifyScript_SameDigest_Passes`, `VerifyScript_StaleImage_Fails`, `VerifyScript_UnhealthyApi_Fails`: run the real script with fake `docker`, `curl` and `sleep` binaries on `PATH` (copy falalo's `RunVerify`: fake `docker` echoes `container-id` for `compose` and the running image for `inspect`; `curl` exits 0, or exits 1 for the unhealthy case; `sleep` exits 0). The stale case asserts `stale image`; the unhealthy case makes `curl` exit non-zero and asserts `did not answer /health`.
- `Env_CarriesProductionSettings`: `RenderedEnv()` (the helper shown in Task 3) contains the exact lines `ASPNETCORE_ENVIRONMENT='Production'`, `ConnectionStrings__Default='Data Source=/app/data/clockin.db'`, `Storage__UploadsDirectory='/app/data/uploads'`, `Auth__Issuer='ClockIn.Api'`, `Auth__Audience='ClockIn.Api'`, `Auth__TokenLifetimeHours='12'`, `Auth__Admins__0__Username='head'`, `Auth__Admins__1__Username='deputy'`, `Auth__SigningKey='test-signing-material-0123456789abcdef0123456789abcdef'`, `Auth__Admins__0__Password='head-test'`, `Auth__Admins__1__Password='deputy-test'` — in this order.

Add the trigger tests to `DeployTests.cs`:

- `Smoke_RerunsWhenOnlyTheEnvChanges`: run twice with different `headPassword`; `smoke` triggers differ.
- `GhcrLogin_RerunsWhenTheTokenChanges`: run twice with different `GHCR_TOKEN`; `ghcr-login` triggers differ.
- `RemoteSteps_IncludeDropletHostInTriggers`: every `Command` and `CopyToRemote` trigger list contains `165.232.33.196`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: FAIL — `Deploy` and the compose/verify files do not exist.

- [ ] **Step 3: Write `docker-compose.yml`**

```yaml
# The clock-in API on the shared droplet. Deploy.cs copies this to /opt/clock-in and runs it
# with CLOCKIN_IMAGE set to the digest CI published.
services:
  api:
    image: ${CLOCKIN_IMAGE:?set CLOCKIN_IMAGE}
    restart: unless-stopped
    env_file: .env
    # Loopback only: nginx on the same box is the only client.
    ports:
      - "127.0.0.1:8082:8080"
    # Shared 1 GB droplet: cap the footprint so the .NET GC sizes its heap to the cgroup.
    mem_limit: 256m
    mem_reservation: 128m
    healthcheck:
      # The runtime image has no wget/curl: bash /dev/tcp proves Kestrel is listening.
      test: ["CMD-SHELL", "bash -c 'cat < /dev/null > /dev/tcp/127.0.0.1/8080'"]
      interval: 60s
      timeout: 5s
      retries: 3
      start_period: 30s
    volumes:
      - clock-in-data:/app/data

volumes:
  clock-in-data:
    name: clock-in-data
```

- [ ] **Step 4: Write `remote/verify-image.sh`**

The script takes the expected image reference, fails unless `docker compose ps -q api` returns a container, compares `docker inspect --format '{{.Config.Image}}'` with the expected reference, then polls `curl -fsS http://127.0.0.1:8082/health` up to 30 times with a 2-second sleep. On timeout it prints `api did not answer /health within 60s` and exits 1.

- [ ] **Step 5: Implement `Deploy.Create`**

Build one `ConnectionArgs { Host = DropletHost, User = DropletUser, PrivateKey = PrivateKey }` and a linear chain with `DependsOn` on the previous resource. The first step has no predecessor and no `DependsOn` — falalo's `Chain` starts from an `After` resource (its IP assignment), which this stack does not have; adapt it so `Chain` begins with a null last resource. Compute `envHash = EnvFile.Apply(Sha256)`, `loginNonce = GhcrReadToken.Apply(Sha256)`, and `On(values...) = [DropletHost, ...values]` so every step reruns when the target host changes. Copy falalo's `Quote()` helper for single-quoting `GhcrUser` and `Image` rather than interpolating them raw.

Commands:

| Step | Command | Trigger |
|---|---|---|
| `ghcr-login` | `docker login ghcr.io -u {Quote(GhcrUser)} --password-stdin` with `GhcrReadToken` as secret stdin | `On(loginNonce)` |
| `write-env` | `mkdir -p /opt/clock-in && umask 077 && cat > /opt/clock-in/.env` with the rendered env as secret stdin | `On(envHash)` |
| `copy-compose` | copy `docker-compose.yml` to `/opt/clock-in/docker-compose.yml` | file SHA-256 + host |
| `copy-verify` | copy `remote/verify-image.sh` to `/opt/clock-in/verify-image.sh` | file SHA-256 + host |
| `compose-up` | `cd /opt/clock-in && export CLOCKIN_IMAGE={Quote(Image)} && docker compose pull -q && docker compose up -d && bash ./verify-image.sh "$CLOCKIN_IMAGE"` | image digest + env hash + host |
| `vhost-http` | `mkdir -p /var/www/certbot && if [ ! -f /etc/letsencrypt/live/{host}/fullchain.pem ]; then cat > /etc/nginx/sites-available/clock-in-api && ln -sf /etc/nginx/sites-available/clock-in-api /etc/nginx/sites-enabled/clock-in-api; fi; nginx -t && systemctl reload nginx` with the HTTP-only vhost as stdin | api host |
| `certbot` | `certbot certonly --webroot -w /var/www/certbot -d {host} --non-interactive --agree-tos --register-unsafely-without-email --keep-until-expiring` | api host |
| `vhost-tls` | `cat > /etc/nginx/sites-available/clock-in-api && ln -sf /etc/nginx/sites-available/clock-in-api /etc/nginx/sites-enabled/clock-in-api && nginx -t && systemctl reload nginx` with the TLS vhost as stdin | rendered vhost SHA-256 + host |
| `smoke` | `curl -fsS --retry 5 --retry-delay 2 https://{host}/health` | image digest + env hash + host |

Set `Logging = Logging.Stderr` on every `Command` so stdout/stderr cannot echo the secret stdin. `CopyToRemote` sources are `FileAsset`s resolved from `AppContext.BaseDirectory`, so add `None Include="../docker-compose.yml" CopyToOutputDirectory="PreserveNewest" Link="docker-compose.yml"` and the same for `../remote/verify-image.sh` to `Infra.csproj` in this task.

- [ ] **Step 6: Wire `Deploy.Create` into `ClockInStack`**

Pass the host, private key, image, `GHCR_USER`, `GHCR_TOKEN`, rendered env and droplet host/user. Assign the returned dictionary to `DeployChain`.

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test infrastructure/Tests/Tests.csproj`
Expected: PASS, including the env-content and trigger tests.

- [ ] **Step 8: Commit**

```bash
git add infrastructure
git commit -m "feat(infra): deploy the API over SSH with a digest-pinned image"
```

### Task 5: Site, image and release scripts

**Files:**
- Create: `infrastructure/scripts/lib.sh`
- Create: `infrastructure/scripts/resolve-image.sh`
- Create: `infrastructure/scripts/publish-site.sh`
- Create: `infrastructure/scripts/release-site.sh`
- Create: `infrastructure/Tests/ReleaseSiteTests.cs`

**Interfaces:**
- Consumes: `pulumi stack output apiBaseUrl` / `siteAppId`; the build repo deploy key; the DigitalOcean token.
- Produces:
  - `lib.sh` exports `INFRA_DIR`, `REPO`, `SITE_BUILD_REPO`, `PROJECT`, `stack_name()` and `env_name()`.
  - `resolve-image.sh <full-sha>` prints `ghcr.io/stelele/clock-in-api@sha256:…` or nothing.
  - `publish-site.sh` reads `API_BASE_URL`, `SHA`, `SITE_REPO`, `WORK_DIR`; generates the site and pushes the build repo.
  - `release-site.sh` reads `APP_ID` and `DIGITALOCEAN_TOKEN`; starts an App Platform deployment and polls until `ACTIVE`.

- [ ] **Step 1: Write the failing release-site tests**

Copy the falalo `ReleaseSiteTests` pattern with the script path changed to `infrastructure/scripts/release-site.sh` and the repo-root finder changed to look for `infrastructure/Pulumi.yaml`. Tests:

- `DeploymentGoesActive_Passes`: phases `BUILDING`, `DEPLOYING`, `ACTIVE` → exit 0 and `site is live`.
- `OneFailedPoll_KeepsWaiting`: phases `BUILDING`, `NETWORK_FAILURE`, `ACTIVE` → exit 0.
- `DeploymentDoesNotGoLive_FailsNamingThePhase`: theory over `ERROR`, `CANCELED`, `SUPERSEDED` → exit 1 and the phase appears in output.
- `DeploymentNeverFinishes_Fails`: only `BUILDING` → exit 1 and `still BUILDING`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter ReleaseSiteTests`
Expected: FAIL — the script does not exist.

- [ ] **Step 3: Implement `lib.sh`**

```bash
INFRA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REPO="Stelele/clock-in-out-app"
SITE_BUILD_REPO="Stelele/clock-in-out-site-build"
PROJECT="clock-in-out-app"
# Repository secrets the workflows may reference; verify.sh checks each exists.
GH_SECRETS=(PULUMI_ACCESS_TOKEN)

stack_name() {
  if [[ -n "${PULUMI_STACK:-}" ]]; then
    echo "$PULUMI_STACK"
  else
    gh variable get PULUMI_STACK --repo "$REPO" 2>/dev/null || true
  fi
}

env_name() {
  if [[ -n "${PULUMI_ENV:-}" ]]; then
    echo "$PULUMI_ENV"
  else
    gh variable get PULUMI_ENV --repo "$REPO" 2>/dev/null || true
  fi
}
```

- [ ] **Step 4: Implement `resolve-image.sh`**

Use the GHCR registry token endpoint with `GH_TOKEN`, request the manifest with the OCI and Docker accept headers, extract `Docker-Content-Digest` with `awk`, and print the digest reference only when it matches `^sha256:[0-9a-f]{64}$`. This is the falalo script with `stelele/falalo-api` replaced by `stelele/clock-in-api`.

- [ ] **Step 5: Implement `publish-site.sh`**

Adapt falalo's `publish-site.sh`: require `API_BASE_URL`, `SHA`, `SITE_REPO`, `WORK_DIR`. Run `NUXT_PUBLIC_API_BASE_URL="$API_BASE_URL" pnpm --dir frontend generate`. Clone the build repo into `$WORK_DIR/site-build`, remove all tracked files, copy `frontend/.output/public/.` into it, `git add -A`, exit successfully when the staged diff is empty, otherwise commit `deploy ${SHA}` as `clock-in-deploy <noreply@github.com>` and push `HEAD:main`.

- [ ] **Step 6: Implement `release-site.sh`**

Adapt falalo's `release-site.sh` unchanged except the comments. Require `APP_ID` and `DIGITALOCEAN_TOKEN`. POST `{"force_build":true}` to `https://api.digitalocean.com/v2/apps/${APP_ID}/deployments` with the token in a file descriptor, parse the deployment id with Node (the runner has Node), then poll `deployments/${id}` up to 60 times with a 10-second sleep. One failed poll keeps the last phase. `ACTIVE` exits 0; `ERROR`, `CANCELED` or `SUPERSEDED` exits 1 naming the phase; a timeout exits 1 with `still <phase>`.

- [ ] **Step 7: Run the tests and shell syntax checks**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter ReleaseSiteTests`
Expected: PASS.

Run: `bash -n infrastructure/scripts/*.sh`
Expected: no output.

- [ ] **Step 8: Commit**

```bash
git add infrastructure/scripts infrastructure/Tests/ReleaseSiteTests.cs
git commit -m "feat(infra): publish and release the static site"
```

### Task 6: CI and OCR review workflows

**Files:**
- Create: `.github/workflows/ci.yml`
- Create: `.github/workflows/ocr-review.yml`
- Create: `infrastructure/Tests/WorkflowTests.cs`

**Interfaces:**
- Consumes: `backend/Dockerfile`, `frontend/pnpm-lock.yaml`, `infrastructure/Tests/Tests.csproj`.
- Produces: `ci` with jobs `backend`, `frontend`, `docker`, `infra` and a main-only `publish` job; `ocr-review` delegating to `Stelele/ocr-review`.

- [ ] **Step 1: Write the failing CI and OCR tests**

`WorkflowTests.cs` loads YAML with `YamlDotNet` from the repo root. Add:

- `Ci_PublishNeedsAllGatesAndMainPushOnly`: `publish.needs` contains `backend`, `frontend`, `docker`, `infra`; `publish.if` contains `github.ref == 'refs/heads/main'` and `github.event_name == 'push'`.
- `Ci_DockerBuildsAndChecksHealth`: the `docker` job has a step containing `docker build` and a step containing `/health`.
- `Ci_InfraRunsTheInfraTests`: the `infra` job has a step containing `dotnet test infrastructure/Tests/Tests.csproj`.
- `Ci_FrontendRunsLockfileTypecheckTestsAndGenerate`: the `frontend` job has steps containing `pnpm install --frozen-lockfile`, `pnpm typecheck`, `pnpm test` and `pnpm generate`.
- `Ci_AllJobsRunOnGitHubHostedRunners`: every job in `ci.yml` has `runs-on: ubuntu-latest`, and no workflow uses `self-hosted`.
- `OcrReview_UsesReusableWorkflow`: the `review` job's `uses` starts with `Stelele/ocr-review/.github/workflows/ocr-review.yml@` and the job has `secrets: inherit`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter WorkflowTests`
Expected: FAIL — the workflow files do not exist.

- [ ] **Step 3: Implement `ci.yml`**

Top level: `on: push: branches: [main]` and `pull_request`; concurrency `ci-${{ github.ref }}` with cancel-in-progress; `permissions: contents: read`; `defaults: run: shell: bash`. All jobs run on `ubuntu-latest`.

- `backend`: `actions/checkout@v4`; `actions/setup-dotnet@v4` with `10.0.x`; `dotnet test backend/ClockIn.Api.Tests/ClockIn.Api.Tests.csproj -c Release`.
- `frontend`: `actions/checkout@v4`; `pnpm/action-setup@73e46992e05b19abd31f2f3c20e0e7370d762115 # v6.1.1` with `version: 12.26.0`; `actions/setup-node@v4` with `node-version: '24'`, `cache: pnpm`, `cache-dependency-path: frontend/pnpm-lock.yaml`; `defaults: run: working-directory: frontend`; steps `pnpm install --frozen-lockfile`, `pnpm typecheck`, `pnpm test`, `pnpm generate`.
- `docker`: needs `backend` and `frontend`; `actions/checkout@v4`; build `clock-in-api:ci` from `backend`; run it with `ConnectionStrings__Default=Data Source=/app/data/clockin.db` and `Storage__UploadsDirectory=/app/data/uploads` on a random loopback port (`-p 127.0.0.1::8080`); poll `http://127.0.0.1:${port}/health` for `"status":"ok"`; always remove the container (`if: always()`).
- `infra`: `actions/checkout@v4`; `actions/setup-dotnet@v4` with `10.0.x`; `dotnet test infrastructure/Tests/Tests.csproj -c Release`.
- `publish`: main push only (`if: github.ref == 'refs/heads/main' && github.event_name == 'push'`); needs all four gates (`[backend, frontend, docker, infra]`); permissions `contents: read` and `packages: write`; `actions/checkout@v4`; `docker/login-action@c94ce9fb468520275223c153574b00df6fe4bcc9 # v3.7.0` with `registry: ghcr.io`, `username: ${{ github.actor }}`, `password: ${{ github.token }}`; `docker/setup-buildx-action@8d2750c68a42422c14e847fe6c8ac0403b4cbd6f # v3.12.0`; `docker/build-push-action@10e90e3645eae34f1e60eeb005ba3a3d33f178e8 # v6.19.2` with `context: backend`, `push: true`, tags `ghcr.io/stelele/clock-in-api:${{ github.sha }}` and `:latest`, and label `org.opencontainers.image.source=https://github.com/${{ github.repository }}`.

These are the estate's existing pins (falalo's `ci.yml`); `actions/*` stay on their major tags. Use `${{ github.token }}`, not `${{ secrets.GITHUB_TOKEN }}`, so the only `secrets.*` reference in any workflow is `secrets.PULUMI_ACCESS_TOKEN`.

- [ ] **Step 4: Implement `ocr-review.yml`**

```yaml
name: ocr-review
on:
  pull_request:
    types: [opened, synchronize, reopened]
permissions:
  contents: write
  pull-requests: write
jobs:
  review:
    name: ai code review
    uses: Stelele/ocr-review/.github/workflows/ocr-review.yml@main
    secrets: inherit
```

Omit `with: runner` so the reusable workflow uses its `ubuntu-latest` default for this public repo.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter WorkflowTests`
Expected: PASS for the CI and OCR tests.

- [ ] **Step 6: Commit**

```bash
git add .github/workflows/ci.yml .github/workflows/ocr-review.yml infrastructure/Tests/WorkflowTests.cs
git commit -m "ci: test, container-check and publish the API"
```

### Task 7: Deploy and preview workflows

**Files:**
- Create: `.github/workflows/deploy.yml`
- Create: `.github/workflows/infra-preview.yml`
- Modify: `infrastructure/Tests/WorkflowTests.cs`

**Interfaces:**
- Consumes: `infrastructure/scripts/resolve-image.sh`, `publish-site.sh`, `release-site.sh`; stack outputs `apiBaseUrl` and `siteAppId`; ESC environment variables.
- Produces: a production deploy gated by green `ci` on `main`, and a PR preview that comments on infra changes.

- [ ] **Step 1: Write the failing deploy and preview tests**

Add to `WorkflowTests.cs`:

- `Deploy_IgnoresCiRunsFromPullRequests`: the `changes` job's `if` contains `github.event.workflow_run.event == 'push'` and `github.event.workflow_run.conclusion == 'success'`.
- `Deploy_AlwaysRunsBothJobs`: the `backend` and `frontend` jobs have no `if`.
- `Deploy_DispatchTakesTheCommitToRollBackTo`: `on.workflow_dispatch.inputs` contains `sha`.
- `Deploy_PassesPulumiTokenAndStack`: the `backend` and `frontend` jobs both set `PULUMI_ACCESS_TOKEN` to `${{ secrets.PULUMI_ACCESS_TOKEN }}` and `PULUMI_STACK` to `${{ vars.PULUMI_STACK }}`; the `frontend` job also sets `PULUMI_ENV` to `${{ vars.PULUMI_ENV }}`.
- `Deploy_UsesEscForFrontendSitePublishAndRelease`: the `frontend` job's step scripts contain `pulumi env run "$PULUMI_ENV"` twice, and its `env` map does not contain `SITE_BUILD_DEPLOY_KEY` or `DIGITALOCEAN_TOKEN`.
- `Preview_SkipsForksAndUnsetStack`: the `preview` job's `if` contains `vars.PULUMI_STACK != ''` and `github.event.pull_request.head.repo.full_name == github.repository`; the `paths` list contains `infrastructure/**`.
- `Preview_PreviewsWithTheBaseCommitImage`: the preview script contains `github.event.pull_request.base.sha` and the 64-zero placeholder digest.
- `Workflow_SecretReferencesOnlyPulumiAccessToken`: read every `.github/workflows/*.yml` file, regex `secrets\.([A-Za-z0-9_]+)`, and assert every match is `PULUMI_ACCESS_TOKEN`.
- `Workflow_PinsThirdPartyActionsToACommit`: across `ci.yml`, `deploy.yml` and `infra-preview.yml` (not `ocr-review.yml`, whose reusable workflow is deliberately `@main`, as in falalo), every step `uses` value that does not start with `actions/` matches `@[0-9a-f]{40}$`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter WorkflowTests`
Expected: FAIL — the deploy and preview workflows do not exist.

- [ ] **Step 3: Implement `deploy.yml`**

Triggers: `workflow_run` for `ci` on `main`, completed; `workflow_dispatch` with an optional `sha` input. Concurrency `deploy-production` with `cancel-in-progress: false`. Top-level permissions `contents: read`; `defaults: run: shell: bash`; every job on `ubuntu-latest`.

`changes` job: guard on `workflow_dispatch` or (`workflow_run.conclusion == 'success'` and `workflow_run.event == 'push'`); job permissions `contents: read` and `actions: read` (for `gh run list`); checkout `github.event.workflow_run.head_sha || github.sha` with `fetch-depth: 0`; resolve `sha` from the input or `HEAD_SHA`; reject an input that is not a full 40-character SHA or is not an ancestor of `HEAD`; on dispatch, reject non-`refs/heads/main`, wait up to 12 times for the `ci` run to appear (falalo's `gh run list --workflow=ci --branch=main --event=push --commit="$SHA" --json headSha,conclusion --limit=1` with `jq`), and require its conclusion to be `success`. `env: GH_TOKEN: ${{ github.token }}`. Output `sha`.

`backend` job: needs `changes`; permissions `contents: read` and `packages: read`; env `SHA`, `PULUMI_ACCESS_TOKEN`, `PULUMI_STACK`, `GHCR_USER: stelele`, `GHCR_TOKEN: ${{ github.token }}`. Checkout the newest validated program (`github.event.workflow_run.head_sha || github.sha`); resolve the image in a step with `env: GH_TOKEN: ${{ github.token }}` — `image="$(bash infrastructure/scripts/resolve-image.sh "$SHA")"`, fail when it is empty, `echo "CLOCKIN_IMAGE=${image}" >> "$GITHUB_ENV"`; then run `pulumi/actions@0ce33695f880624d4f27bd6db25e680c7df4d551 # v7.2.0` with `command: up`, `stack-name: ${{ vars.PULUMI_STACK }}`, `work-dir: infrastructure`, `comment-on-summary: true`, `suppress-outputs: true`.

`frontend` job: needs `[changes, backend]`; permissions `contents: read`; env `SHA`, `PULUMI_ACCESS_TOKEN`, `PULUMI_STACK`, `PULUMI_ENV`. Checkout `needs.changes.outputs.sha`; set up pnpm (`pnpm/action-setup` with `version: 12.26.0`) and Node 24 as in `ci.yml`; `pnpm install --frozen-lockfile` in `frontend`; `pulumi/setup-pulumi@b374ceb6168550de27c6eba92e01c1a774040e11 # v2.0.0`; then two steps, each running through `pulumi env run "$PULUMI_ENV" -- bash -c '…'`:

1. Build/publish: read `apiBaseUrl` from `pulumi stack output apiBaseUrl --stack "$PULUMI_STACK" --cwd infrastructure`, write `SITE_BUILD_DEPLOY_KEY` to a `umask 077` temp file, pin GitHub's published `ssh-ed25519` host key (`github.com ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl`) in a temp `known_hosts`, set `GIT_SSH_COMMAND` with `-i key -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=...`, `SITE_REPO=git@github.com:Stelele/clock-in-out-site-build.git`, `WORK_DIR=$RUNNER_TEMP`, `API_BASE_URL`, `SHA`, and call `publish-site.sh`.
2. Release: read `siteAppId` from `pulumi stack output siteAppId --stack "$PULUMI_STACK" --cwd infrastructure`, export `APP_ID`, and call `release-site.sh`.

Do not put `DIGITALOCEAN_TOKEN` or `SITE_BUILD_DEPLOY_KEY` in the job `env`; ESC supplies them to the inner command.

- [ ] **Step 4: Implement `infra-preview.yml`**

Trigger on PRs touching `infrastructure/**`, `.github/workflows/infra-preview.yml` or `.github/workflows/deploy.yml`; concurrency per PR with cancel-in-progress; top-level `contents: read`; `defaults: run: shell: bash`; job on `ubuntu-latest`. The `preview` job is skipped unless `vars.PULUMI_STACK != ''` and the PR head is from the same repo; permissions `contents: read`, `packages: read`, `pull-requests: write`; env `PULUMI_ACCESS_TOKEN`, `PULUMI_STACK`, `GHCR_USER: stelele`, `GHCR_TOKEN: ${{ github.token }}`.

Checkout the PR; in a step with `env: GH_TOKEN: ${{ github.token }}` and `BASE_SHA: ${{ github.event.pull_request.base.sha }}`, resolve the base commit's image with `resolve-image.sh "$BASE_SHA"`; if none, use `ghcr.io/stelele/clock-in-api@sha256:` plus 64 zeros and emit a notice; append `CLOCKIN_IMAGE=${image}` to `$GITHUB_ENV`; run `pulumi/actions@0ce33695f880624d4f27bd6db25e680c7df4d551 # v7.2.0` with `command: preview`, `stack-name: ${{ vars.PULUMI_STACK }}`, `work-dir: infrastructure`, `comment-on-pr: true`, `comment-on-summary: true`, `suppress-outputs: true`.

- [ ] **Step 5: Run the workflow tests to verify they pass**

Run: `dotnet test infrastructure/Tests/Tests.csproj --filter WorkflowTests`
Expected: PASS, including the secret-scan and action-pin tests.

- [ ] **Step 6: Commit**

```bash
git add .github/workflows/deploy.yml .github/workflows/infra-preview.yml infrastructure/Tests/WorkflowTests.cs
git commit -m "ci: deploy green main and preview infra changes"
```

### Task 8: Bootstrap, verification and runbook

**Files:**
- Create: `infrastructure/scripts/bootstrap.sh`
- Create: `infrastructure/scripts/verify.sh`
- Create: `docs/operations/deploy.md`

**Interfaces:**
- Consumes: `lib.sh`, the Pulumi stack, ESC, GitHub CLI, `ssh-keygen`, `openssl`.
- Produces: a rerunnable first-time setup; `verify.sh [--pre-deploy]`; the operations runbook.

- [ ] **Step 1: Implement `bootstrap.sh`**

Use `set -euo pipefail`, source `lib.sh`, and print a numbered `── step` line per phase. Each phase skips work that already exists.

1. **Build repo:** if `gh repo view "$SITE_BUILD_REPO"` fails, create it public with description `Generated clock-in-out site, served by DO App Platform`, seed `index.html` with `<!doctype html><title>Clock In</title><p>Clock-in site placeholder.</p>`, commit as `clock-in-deploy`, and push `main`. Then require the repo to be public.
2. **Keys:** generate `~/.ssh/clock-in-deploy` and `~/.ssh/clock-in-site-build` with `ssh-keygen -q -t ed25519 -N ""` when absent. Add `clock-in-site-build.pub` to the build repo as a write deploy key titled `clock-in-deploy` when that title is absent.
3. **Droplet authorization pause:** read `dropletHost`/`dropletUser` from `Pulumi.prod.yaml` (fall back to `165.232.33.196` / `root`), print `~/.ssh/clock-in-deploy.pub`, and loop until `ssh -i "$key" -o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new "$user@$host" true` succeeds. Prompt `Press Enter once the key is installed` between attempts. Never write to the droplet yourself.
4. **Stack:** `STACK="${PULUMI_STACK:-${PULUMI_ORG:-giftmugweni-gmail-com-org}/$PROJECT/prod}"`, `org="${STACK%%/*}"`, `ESC="${PULUMI_ENV:-$org/$PROJECT/prod}"`. `pulumi stack select "$STACK" --cwd "$INFRA_DIR"` or `pulumi stack init "$STACK" --cwd "$INFRA_DIR"`. `pulumi env init "$ESC"` if `pulumi env get "$ESC"` fails. For each missing value, set it with `pulumi env set "$ESC" <path> --secret --string -f -`:
   - `values.environmentVariables.DIGITALOCEAN_TOKEN` — prompt, or use `$DIGITALOCEAN_TOKEN`.
   - `values.environmentVariables.SITE_BUILD_DEPLOY_KEY` — contents of `~/.ssh/clock-in-site-build`.
   - `values.pulumiConfig["clock-in-out-app:deploySshPrivateKey"]` — contents of `~/.ssh/clock-in-deploy`.
   - `values.pulumiConfig["clock-in-out-app:authSigningKey"]` — generate `openssl rand -base64 48` and strip newlines.
   - `values.pulumiConfig["clock-in-out-app:headPassword"]` and `...:deputyPassword` — prompt, or use `$HEAD_PASSWORD` / `$DEPUTY_PASSWORD`.
   Detect existing values with `pulumi env get "$ESC" "$path" >/dev/null 2>&1`; never overwrite. Pipe every value through stdin (`printf '%s' "$value" | pulumi env set ... -f -`) so it never appears in argv.
5. **GitHub configuration:** set variables `PULUMI_STACK="$STACK"` and `PULUMI_ENV="$ESC"`; if `PULUMI_ACCESS_TOKEN` is not already a repo secret, use `$PULUMI_ACCESS_TOKEN` or prompt silently and `gh secret set` via stdin. Do not set any other repository secret.
6. **Verify:** run `PULUMI_STACK="$STACK" PULUMI_ENV="$ESC" bash "$(dirname "${BASH_SOURCE[0]}")/verify.sh" --pre-deploy`.

- [ ] **Step 2: Implement `verify.sh`**

Use `set -uo pipefail`, source `lib.sh`, and a `check <description> <command...>` helper that prints `✓` or `✗` and counts failures without printing secret values.

Checks:

- `PULUMI_STACK` and `PULUMI_ENV` are known (env or repo variables); `pulumi whoami` succeeds.
- GitHub secret `PULUMI_ACCESS_TOKEN` exists; GitHub variables `PULUMI_STACK` and `PULUMI_ENV` exist.
- The ESC environment exists and has every required path: `values.environmentVariables.DIGITALOCEAN_TOKEN`, `values.environmentVariables.SITE_BUILD_DEPLOY_KEY`, and the four `values.pulumiConfig["clock-in-out-app:…"]` keys.
- The build repo is public and has a write deploy key titled `clock-in-deploy`.
- `ssh -i "$HOME/.ssh/clock-in-deploy" -o BatchMode=yes -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new "$dropletUser@$dropletHost" true` succeeds, with `dropletHost`/`dropletUser` read via `pulumi config get --stack "$STACK" --cwd "$INFRA_DIR" dropletHost` (and `dropletUser`, defaulting to `root`).
- Without `--pre-deploy`, read `apiBaseUrl` and `siteUrl` from stack outputs; check `curl -fsS "$apiBaseUrl/health"` and `curl -fsS "$siteUrl"`. If either output is empty, print `not deployed yet` and count a failure.

Exit 1 when any check failed; otherwise print `everything is set up`.

- [ ] **Step 3: Write `docs/operations/deploy.md`**

Cover these sections with exact commands:

- **Where things run:** droplet `165.232.33.196`, `/opt/clock-in`, `127.0.0.1:8082`, volume `clock-in-data`; App Platform app `clock-in-site` from `Stelele/clock-in-out-site-build`; ESC/stack names; the API host default.
- **First deploy:** run `infrastructure/scripts/bootstrap.sh`; install the printed droplet key in `/root/.ssh/authorized_keys`; let bootstrap seed ESC and GitHub; run `verify.sh --pre-deploy`; merge a green `main` commit so `ci` publishes an image and `deploy` runs; run `verify.sh` afterwards.
- **How a deploy runs:** PR CI + preview; merge; `ci` publish; `deploy` `workflow_run`; digest resolution; Pulumi chain; frontend generate/publish/release.
- **Rollback:** `gh workflow run deploy.yml --ref main -f sha=<full sha>`; only a full SHA that is an ancestor of `main` with green `ci` is accepted.
- **Domains:** set `clock-in-out-app:apiDomain` / `clock-in-out-app:siteDomain` in `Pulumi.prod.yaml` (or `pulumi config set`), point DNS at the droplet IP / App Platform, merge, let certbot issue the new API certificate, and add the App Platform custom domain. Mention Let's Encrypt rate limits for sslip.io retries.
- **Secrets:** how to inspect/set ESC values with `pulumi env get` / `pulumi env set --secret --string -f -`; rotating the signing key invalidates admin tokens; rotating the head/deputy password reruns `write-env`/`compose-up`/`smoke`; rotating the build-repo deploy key; rotating `PULUMI_ACCESS_TOKEN`.
- **Troubleshooting:** `docker compose logs api` in `/opt/clock-in`; `nginx -t`; `certbot` webroot `/var/www/certbot`; never use `certbot --nginx`; Ubuntu 24.04 uses `listen 443 ssl http2`; the shared box's memory budget.

- [ ] **Step 4: Check script syntax**

Run: `bash -n infrastructure/scripts/*.sh`
Expected: no output.

- [ ] **Step 5: Commit**

```bash
git add infrastructure/scripts/bootstrap.sh infrastructure/scripts/verify.sh docs/operations/deploy.md
git commit -m "docs(ops): bootstrap, verify and run the first deploy"
```

### Task 9: Final validation and pull request

**Files:**
- No new files; run the checks and open the PR.

- [ ] **Step 1: Run the backend suite**

Run: `dotnet test backend/ClockIn.Api.Tests/ClockIn.Api.Tests.csproj`
Expected: all tests pass; the application code is unchanged.

- [ ] **Step 2: Run the infrastructure suite**

Run: `dotnet test infrastructure/Tests/Tests.csproj -c Release`
Expected: renderer, stack, deploy, release-site and workflow tests pass.

- [ ] **Step 3: Build the Pulumi program**

Run: `dotnet build infrastructure/Infrastructure.slnx -c Release`
Expected: success with no warnings.

- [ ] **Step 4: Run the frontend checks and generate the SPA**

Run in `frontend/`:

```bash
pnpm install --frozen-lockfile
pnpm typecheck
pnpm test
pnpm generate
test -f .output/public/index.html
```

Expected: all pass; `.output/public/index.html` exists.

- [ ] **Step 5: Re-check the container**

Run the Task 1 build/run/health commands again.
Expected: `{"status":"ok"}`.

- [ ] **Step 6: Validate the rendered vhosts with nginx 1.24 on Ubuntu 24.04**

Render both vhosts (the default api host `api.165.232.33.196.sslip.io`) with a temporary console project referencing `infrastructure/Infra/Infra.csproj`, writing `vhost-http.conf` and `vhost-tls.conf` in a scratch directory, then mount them into an `ubuntu:24.04` container. The TLS vhost needs a certificate to exist for `nginx -t` to load the key, so create a throwaway self-signed one at the path the vhost names:

```bash
docker run --rm -v "$PWD/vhost-http.conf:/etc/nginx/conf.d/default.conf:ro" ubuntu:24.04 \
  bash -c 'apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq nginx >/dev/null && nginx -t'
docker run --rm -v "$PWD/vhost-tls.conf:/etc/nginx/conf.d/default.conf:ro" ubuntu:24.04 \
  bash -c 'apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq nginx openssl >/dev/null
    dir=/etc/letsencrypt/live/api.165.232.33.196.sslip.io
    mkdir -p "$dir"
    openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=api.165.232.33.196.sslip.io \
      -keyout "$dir/privkey.pem" -out "$dir/fullchain.pem" 2>/dev/null
    nginx -t'
```

Expected: `syntax is ok` and `test is successful` for both. Remove the temporary harness and files afterwards; do not commit them. The container's `nginx -V` confirms it is the Ubuntu 24.04 build (1.24.0).

- [ ] **Step 7: Scan the workflows and scripts**

Run:

```bash
bash -n infrastructure/scripts/*.sh
rg 'secrets\.' .github/workflows
```

Expected: no syntax errors; every `secrets.` match is `secrets.PULUMI_ACCESS_TOKEN` (OCR's `secrets: inherit` is not a match).

- [ ] **Step 8: Commit any remaining changes and push**

```bash
git status --short
git add -A
git commit -m "chore(infra): validate hosting and CI setup"
git push -u origin feature/hosting-ci
```

- [ ] **Step 9: Open the PR and address review**

```bash
gh pr create --base main --head feature/hosting-ci \
  --title "Hosting & CI: Pulumi infrastructure + GitHub Actions pipeline" \
  --body "Closes #2"
```

Read every OCR review comment and either fix it or reply on the PR explaining why it does not apply. Do not merge until the owner explicitly asks.

- [ ] **Step 10: Record the live-deploy gate**

The first live deploy is intentionally blocked until the owner installs the generated deploy public key on the droplet and `bootstrap.sh` seeds ESC. After that, run `infrastructure/scripts/verify.sh` and confirm `https://api.165.232.33.196.sslip.io/health` and the App Platform site URL. Record the result in the PR.
