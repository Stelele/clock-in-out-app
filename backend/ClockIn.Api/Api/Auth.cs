using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace ClockIn.Api.Api;

public sealed class AdminAccount
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}

public sealed class AuthSettings
{
    public const string SectionName = "Auth";
    public const int MinimumSigningKeyBytes = 32;

    public string SigningKey { get; set; } = "";
    public string Issuer { get; set; } = "ClockIn.Api";
    public string Audience { get; set; } = "ClockIn.Api";
    public int TokenLifetimeHours { get; set; } = 12;
    public List<AdminAccount> Admins { get; set; } = [];

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(SigningKey)
            || Encoding.UTF8.GetByteCount(SigningKey) < MinimumSigningKeyBytes)
        {
            throw new InvalidOperationException(
                $"Auth:SigningKey must be configured with at least {MinimumSigningKeyBytes} bytes.");
        }

        if (TokenLifetimeHours <= 0)
        {
            throw new InvalidOperationException("Auth:TokenLifetimeHours must be positive.");
        }

        if (Admins.Count == 0)
        {
            throw new InvalidOperationException(
                "At least one Auth:Admins account must be configured.");
        }

        foreach (var admin in Admins)
        {
            if (string.IsNullOrWhiteSpace(admin.Username)
                || string.IsNullOrWhiteSpace(admin.Password))
            {
                throw new InvalidOperationException(
                    "Every Auth:Admins entry must have a non-empty Username and Password.");
            }
        }
    }
}

public static class AuthClaimTypes
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
}

public static class AuthRoles
{
    public const string Admin = "admin";
}

public static class AuthPolicies
{
    public const string Admin = "admin";
}

public static class AuthSetup
{
    public static IServiceCollection AddAdminAuth(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var settings = configuration.GetSection(AuthSettings.SectionName).Get<AuthSettings>()
            ?? new AuthSettings();
        settings.Validate();

        services.AddSingleton(settings);
        services.AddSingleton<JwtTokenService>();

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey));
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Issuer,
                    ValidateAudience = true,
                    ValidAudience = settings.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AuthClaimTypes.Name,
                    RoleClaimType = AuthClaimTypes.Role,
                };
            });
        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthPolicies.Admin, policy =>
                policy.RequireAuthenticatedUser().RequireRole(AuthRoles.Admin));
        });

        return services;
    }
}

public sealed class JwtTokenService(AuthSettings settings)
{
    public LoginResponse? Authenticate(string? username, string? password)
    {
        var normalizedUsername = username?.Trim();
        if (string.IsNullOrEmpty(normalizedUsername) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var account = settings.Admins.FirstOrDefault(admin =>
            string.Equals(admin.Username, normalizedUsername, StringComparison.Ordinal)
            && PasswordEquals(admin.Password, password));
        if (account is null)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        var claims = new[]
        {
            new Claim(AuthClaimTypes.Subject, account.Username),
            new Claim(AuthClaimTypes.Name, account.Username),
            new Claim(AuthClaimTypes.Role, AuthRoles.Admin),
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey));
        var token = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims: claims,
            notBefore: now,
            expires: now.AddHours(settings.TokenLifetimeHours),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        var encoded = new JwtSecurityTokenHandler().WriteToken(token);
        return new LoginResponse(encoded, account.Username, AuthRoles.Admin);
    }

    private static bool PasswordEquals(string expected, string provided)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }
}
