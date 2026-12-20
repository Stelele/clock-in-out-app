using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClockIn.Api.Data;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClockIn.Api.Tests;

public class AuthTests : IDisposable
{
    private const string CustomSigningKey =
        "test" + "-custom" + "-signing" + "-key" + "-for" + "-unit" + "-tests" + "-only" + "-0000";

    private readonly string _tempDir;
    private readonly AuthApiFactory _factory;

    public AuthTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-auth-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _factory = new AuthApiFactory(Path.Combine(_tempDir, "test.db"));
    }

    public void Dispose()
    {
        _factory.Dispose();
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task Unauthenticated_correction_returns_401()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/corrections", new
        {
            commandId = Guid.CreateVersion7(),
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = new DateTimeOffset(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2)),
            reason = "Forgot to clock in",
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_import_endpoints_return_401()
    {
        using var client = _factory.CreateClient();

        using var form = new MultipartFormDataContent();
        var upload = await client.PostAsync("/api/staff/import", form);
        Assert.Equal(HttpStatusCode.Unauthorized, upload.StatusCode);

        var confirm = await client.PostAsJsonAsync(
            "/api/staff/import/confirm",
            new { rows = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Unauthorized, confirm.StatusCode);
    }

    [Fact]
    public async Task Protected_read_endpoints_return_401_without_token()
    {
        using var client = _factory.CreateClient();

        foreach (var path in new[] { "/api/dashboard/today", "/api/sheet", "/api/staff" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Admin_token_authorizes_protected_read_endpoints()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        foreach (var path in new[] { "/api/dashboard/today", "/api/sheet", "/api/staff" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Login_with_bad_credentials_returns_401()
    {
        using var client = _factory.CreateClient();

        var wrongPassword = await PostLoginAsync(
            client,
            TestAuth.HeadUsername,
            "definitely-wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);

        var unknownUser = await PostLoginAsync(
            client,
            "nobody",
            TestAuth.HeadPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);

        var empty = await PostLoginAsync(client, "", "");
        Assert.Equal(HttpStatusCode.Unauthorized, empty.StatusCode);
    }

    [Fact]
    public async Task Login_with_good_credentials_returns_admin_token_that_authorizes_import_confirm()
    {
        using var client = _factory.CreateClient();

        var loginResponse = await PostLoginAsync(
            client,
            TestAuth.HeadUsername,
            TestAuth.HeadPassword);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(login);
        Assert.False(string.IsNullOrWhiteSpace(login!.Token));
        Assert.Equal(TestAuth.HeadUsername, login.Username);
        Assert.Equal("admin", login.Role);

        var payload = ReadJwtPayload(login.Token);
        Assert.Equal("admin", payload.GetProperty("role").GetString());
        Assert.Equal(TestAuth.HeadUsername, payload.GetProperty("name").GetString());

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.Token);
        var confirm = await client.PostAsJsonAsync(
            "/api/staff/import/confirm",
            new
            {
                rows = new[]
                {
                    new { row = 2, ecNumber = "00418", name = "T. Ncube", position = "Teacher" },
                },
            });

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var imported = await confirm.Content.ReadFromJsonAsync<ConfirmResponseDto>();
        Assert.NotNull(imported);
        Assert.Equal(1, imported!.Imported);
    }

    [Fact]
    public async Task Both_seeded_admin_accounts_can_log_in()
    {
        using var client = _factory.CreateClient();

        foreach (var (username, password) in new[]
        {
            (TestAuth.HeadUsername, TestAuth.HeadPassword),
            (TestAuth.DeputyUsername, TestAuth.DeputyPassword),
        })
        {
            var response = await PostLoginAsync(client, username, password);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
            Assert.NotNull(login);
            Assert.False(string.IsNullOrWhiteSpace(login!.Token));
            Assert.Equal(username, login.Username);
            Assert.Equal("admin", login.Role);
        }
    }

    [Fact]
    public async Task Custom_admin_accounts_and_signing_key_override_defaults()
    {
        var overrides = new Dictionary<string, string?>
        {
            ["Auth:SigningKey"] = CustomSigningKey,
            ["Auth:Admins:0:Username"] = "principal",
            ["Auth:Admins:0:Password"] = "principal-secret",
            ["Auth:Admins:1:Username"] = "assistant",
            ["Auth:Admins:1:Password"] = "assistant-secret",
        };
        using var customFactory = new AuthApiFactory(
            Path.Combine(_tempDir, "custom.db"),
            overrides);
        using var client = customFactory.CreateClient();

        var principal = await PostLoginAsync(client, "principal", "principal-secret");
        Assert.Equal(HttpStatusCode.OK, principal.StatusCode);

        var assistant = await PostLoginAsync(client, "assistant", "assistant-secret");
        Assert.Equal(HttpStatusCode.OK, assistant.StatusCode);

        var oldDefault = await PostLoginAsync(
            client,
            TestAuth.HeadUsername,
            TestAuth.HeadPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, oldDefault.StatusCode);
    }

    [Fact]
    public async Task Token_without_admin_role_is_forbidden()
    {
        var overrides = new Dictionary<string, string?>
        {
            ["Auth:SigningKey"] = CustomSigningKey,
        };
        using var customFactory = new AuthApiFactory(
            Path.Combine(_tempDir, "role.db"),
            overrides);
        using var client = customFactory.CreateClient();
        var nonAdminToken = CreateJwt(CustomSigningKey, "teacher", role: "teacher");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", nonAdminToken);

        var read = await client.GetAsync("/api/staff");
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);

        var correction = await client.PostAsJsonAsync("/api/corrections", new
        {
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = new DateTimeOffset(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2)),
            reason = "Forgot to clock in",
        });
        Assert.Equal(HttpStatusCode.Forbidden, correction.StatusCode);
    }

    [Fact]
    public async Task Correction_uses_authenticated_username_and_ignores_client_supplied_corrected_by()
    {
        SeedStaff("00312", "P. Moyo", "Teacher", active: true);
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(
            client,
            TestAuth.DeputyUsername,
            TestAuth.DeputyPassword);

        var response = await client.PostAsJsonAsync("/api/corrections", new
        {
            commandId = Guid.CreateVersion7(),
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = new DateTimeOffset(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2)),
            reason = "Forgot to clock in",
            correctedBy = "spoofed-by-client",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        var corrected = Assert.IsType<PunchCorrected>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.Equal(TestAuth.DeputyUsername, corrected.CorrectedBy);
    }

    [Fact]
    public async Task Staff_lookup_returns_name_and_position_for_known_active_ec_without_token()
    {
        SeedStaff("00312", "P. Moyo", "Teacher", active: true);
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/staff/lookup?ec=00312");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<StaffLookupDto>();
        Assert.NotNull(body);
        Assert.Equal(new StaffLookupDto("00312", "P. Moyo", "Teacher", "out"), body);
    }

    [Fact]
    public async Task Staff_lookup_returns_404_for_unknown_or_inactive_ec_and_400_when_blank()
    {
        SeedStaff("00999", "A. Inactive", "Teacher", active: false);
        using var client = _factory.CreateClient();

        var unknown = await client.GetAsync("/api/staff/lookup?ec=99999");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("unknown_ec", await ReadErrorCodeAsync(unknown));

        var inactive = await client.GetAsync("/api/staff/lookup?ec=00999");
        Assert.Equal(HttpStatusCode.NotFound, inactive.StatusCode);

        var blank = await client.GetAsync("/api/staff/lookup?ec=");
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
    }

    private void SeedStaff(string ecNumber, string name, string position, bool active)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.StaffList.Add(new StaffListRow
        {
            EcNumber = ecNumber,
            Name = name,
            Position = position,
            IsActive = active,
        });
        db.SaveChanges();
    }

    private static Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string username,
        string password)
    {
        return client.PostAsJsonAsync("/api/auth/login", new { username, password });
    }

    private static JsonElement ReadJwtPayload(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(
            payload.Length + (4 - payload.Length % 4) % 4,
            '=');
        using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
        return document.RootElement.Clone();
    }

    private static string CreateJwt(string signingKey, string username, string? role)
    {
        var header = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            alg = "HS256",
            typ = "JWT",
        }));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = username,
            ["name"] = username,
            ["iss"] = "ClockIn.Api",
            ["aud"] = "ClockIn.Api",
            ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
        };
        if (role is not null)
        {
            claims["role"] = role;
        }

        var payload = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(claims));
        var headerPayload = $"{header}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingKey));
        var signature = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(headerPayload)));
        return $"{headerPayload}.{signature}";
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private sealed record LoginResponseDto(string Token, string Username, string Role);

    private sealed record ConfirmResponseDto(int Imported);

    private sealed record StaffLookupDto(string EcNumber, string Name, string Position, string Status);

    private sealed class AuthApiFactory(
        string dbPath,
        IReadOnlyDictionary<string, string?>? overrides = null)
        : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
            builder.UseSetting(
                "Storage:UploadsDirectory",
                Path.Combine(Path.GetDirectoryName(dbPath)!, "uploads"));
            if (overrides is not null)
            {
                foreach (var (key, value) in overrides)
                {
                    builder.UseSetting(key, value);
                }
            }
        }
    }
}

internal static class TestAuth
{
    public const string HeadUsername = "head";
    public const string HeadPassword = "head" + "-pilot" + "-2026";
    public const string DeputyUsername = "deputy";
    public const string DeputyPassword = "deputy" + "-pilot" + "-2026";

    public static async Task AuthenticateAsync(
        HttpClient client,
        string username = HeadUsername,
        string password = HeadPassword)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { username, password });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body!.Token));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.Token);
    }

    private sealed record LoginResponseDto(string Token, string Username, string Role);
}
