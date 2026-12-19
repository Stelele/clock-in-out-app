using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ClockIn.Api.Tests;

public class CorsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WebApplicationFactory<global::Program> _factory;

    public CorsTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-cors-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _factory = new CorsApiFactory(Path.Combine(_tempDir, "test.db"));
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
    public async Task Get_with_origin_returns_allow_origin_header()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "http://localhost:3000");

        using var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        Assert.Equal(
            "*",
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Options_preflight_returns_cors_headers()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/punches");
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(
            "*",
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.NotEmpty(response.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.NotEmpty(response.Headers.GetValues("Access-Control-Allow-Headers").Single());
    }

    private sealed class CorsApiFactory(string dbPath)
        : WebApplicationFactory<global::Program>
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
