namespace Tests;

public class RendererTests
{
    [Fact]
    public void ApiHost_NoDomain_UsesSslip() =>
        Assert.Equal("api.165.232.33.196.sslip.io", ApiHost.For("165.232.33.196", null));

    [Fact]
    public void ApiHost_Domain_Wins() =>
        Assert.Equal("api.school.example", ApiHost.For("165.232.33.196", "api.school.example"));

    [Fact]
    public void ApiHost_RejectsInjection() =>
        Assert.Throws<ArgumentException>(() => ApiHost.For("1.2.3.4", "x; rm -rf /"));

    [Fact]
    public void EnvFile_EscapesDollarAndQuotes() =>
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

    [Fact]
    public void EnvFile_RejectsNewlineNamingKey() =>
        Assert.Contains("Auth__SigningKey", Assert.Throws<ArgumentException>(() =>
            EnvFile.Render([new("Auth__SigningKey", "top\nsecret")])).Message);

    [Fact]
    public void EnvFile_RejectsInvalidKey() =>
        Assert.Throws<ArgumentException>(() => EnvFile.Render([new("BAD KEY", "v")]));

    [Fact]
    public void Vhost_WithoutCert_HasNoSslDirectives()
    {
        var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: false);
        Assert.DoesNotContain("ssl_certificate", vhost);
        Assert.DoesNotContain("listen 443", vhost);
        Assert.Contains("root /var/www/certbot;", vhost);
    }

    [Fact]
    public void Vhost_WithCert_ProxiesToLoopback8082()
    {
        var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: true);
        Assert.Contains("proxy_pass http://127.0.0.1:8082;", vhost);
        Assert.Contains("client_max_body_size 8m;", vhost);
        Assert.Contains("return 301 https://", vhost);
        Assert.Contains("ssl_certificate /etc/letsencrypt/live/api.165.232.33.196.sslip.io/fullchain.pem;", vhost);
    }

    [Fact]
    public void Vhost_WithCert_EnablesHttp2TheWayUbuntu2404NginxAccepts()
    {
        var vhost = NginxVhost.Render("api.165.232.33.196.sslip.io", withTls: true);
        Assert.Contains("listen 443 ssl http2;", vhost);
        Assert.Contains("listen [::]:443 ssl http2;", vhost);
        Assert.DoesNotContain("http2 on;", vhost);
    }
}
