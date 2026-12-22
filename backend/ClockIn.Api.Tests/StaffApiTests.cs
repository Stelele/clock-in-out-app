using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ClockIn.Api.Tests;

public class StaffApiTests : IDisposable
{
    private readonly string _tempDir;
    private readonly StaffApiFactory _factory;

    public StaffApiTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-staff-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _factory = new StaffApiFactory(Path.Combine(_tempDir, "test.db"));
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

    private static async Task<StaffDto> CreateStaffAsync(
        HttpClient client,
        string ecNumber = "00312",
        string name = "P. Moyo",
        string position = "Teacher")
    {
        using var response = await client.PostAsJsonAsync(
            "/api/staff",
            new { ecNumber, name, position });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<StaffDto>();
        Assert.NotNull(dto);
        return dto!;
    }

    [Fact]
    public async Task Create_then_list_contains_staff()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        await CreateStaffAsync(client);

        var staff = await client.GetFromJsonAsync<List<StaffDto>>("/api/staff");
        Assert.NotNull(staff);
        var member = Assert.Single(staff!);
        Assert.Equal("00312", member.EcNumber);
        Assert.Equal("P. Moyo", member.Name);
        Assert.Equal("Teacher", member.Position);
        Assert.True(member.Active);
    }

    [Fact]
    public async Task Create_duplicate_returns_conflict()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await CreateStaffAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/staff",
            new { ecNumber = "00312", name = "Other", position = "Teacher" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<StaffErrorDto>();
        Assert.Equal("duplicate_ec", error!.Code);
    }

    [Fact]
    public async Task Create_with_empty_fields_returns_bad_request()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        using var response = await client.PostAsJsonAsync(
            "/api/staff",
            new { ecNumber = " ", name = "P. Moyo", position = "Teacher" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<StaffErrorDto>();
        Assert.Equal("invalid_ec_number", error!.Code);
    }

    [Fact]
    public async Task Update_changes_name_and_position()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await CreateStaffAsync(client);

        using var response = await client.PutAsJsonAsync(
            "/api/staff/00312",
            new { name = "P. Moyo-Ncube", position = "Deputy Head" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var staff = await client.GetFromJsonAsync<List<StaffDto>>("/api/staff");
        var member = Assert.Single(staff!);
        Assert.Equal("P. Moyo-Ncube", member.Name);
        Assert.Equal("Deputy Head", member.Position);
    }

    [Fact]
    public async Task Update_unknown_ec_returns_not_found()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        using var response = await client.PutAsJsonAsync(
            "/api/staff/99999",
            new { name = "Ghost", position = "Teacher" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Deactivate_then_reactivate_flips_active()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await CreateStaffAsync(client);

        using var deactivated = await client.PostAsync("/api/staff/00312/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        var afterDeactivate = await client.GetFromJsonAsync<List<StaffDto>>("/api/staff");
        Assert.False(Assert.Single(afterDeactivate!).Active);

        using var reactivated = await client.PostAsync("/api/staff/00312/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        var afterReactivate = await client.GetFromJsonAsync<List<StaffDto>>("/api/staff");
        Assert.True(Assert.Single(afterReactivate!).Active);
    }

    [Fact]
    public async Task Deactivate_twice_returns_conflict()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await CreateStaffAsync(client);

        using var first = await client.PostAsync("/api/staff/00312/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await client.PostAsync("/api/staff/00312/deactivate", null);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var error = await second.Content.ReadFromJsonAsync<StaffErrorDto>();
        Assert.Equal("already_inactive", error!.Code);
    }

    [Fact]
    public async Task Write_without_token_returns_unauthorized()
    {
        using var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/staff",
            new { ecNumber = "00312", name = "P. Moyo", position = "Teacher" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed record StaffDto(string EcNumber, string Name, string Position, bool Active);

    private sealed record StaffErrorDto(string Code, string Message);

    private sealed class StaffApiFactory(string dbPath) : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
            builder.UseSetting(
                "Storage:UploadsDirectory",
                Path.Combine(Path.GetDirectoryName(dbPath)!, "uploads"));
        }
    }
}
