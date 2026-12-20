using Microsoft.AspNetCore.Mvc;

namespace ClockIn.Api.Api;

public sealed class LoginRequest
{
    public string? Username { get; set; }
    public string? Password { get; set; }
}

public sealed record LoginResponse(string Token, string Username, string Role);

public sealed record AuthError(string Code, string Message);

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/login", (
                [FromBody] LoginRequest? request,
                JwtTokenService tokens) =>
            {
                var response = tokens.Authenticate(request?.Username, request?.Password);
                return response is not null
                    ? Results.Ok(response)
                    : Results.Json(
                        new AuthError("invalid_credentials", "Invalid username or password."),
                        statusCode: 401);
            })
            .Produces<LoginResponse>(StatusCodes.Status200OK)
            .Produces<AuthError>(StatusCodes.Status401Unauthorized)
            .AllowAnonymous();

        return app;
    }
}
