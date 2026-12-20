using Microsoft.AspNetCore.Mvc;

namespace ClockIn.Api.Api;

public static class PunchEndpoints
{
    public static IEndpointRouteBuilder MapPunchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/punches", async (
                [FromForm] PunchRequest request,
                PunchCommandHandler handler,
                CancellationToken ct) =>
            {
                var outcome = await handler.HandleAsync(request, ct);
                return outcome.Response is not null
                    ? Results.Ok(outcome.Response)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .WithMetadata(new RequestSizeLimitAttribute(PunchCommandHandler.MaxPhotoBytes + 256 * 1024))
            .Produces<PunchResponse>(StatusCodes.Status200OK)
            .Produces<PunchError>(StatusCodes.Status400BadRequest)
            .Produces<PunchError>(StatusCodes.Status404NotFound)
            .Produces<PunchError>(StatusCodes.Status409Conflict)
            .Produces<PunchError>(StatusCodes.Status413RequestEntityTooLarge)
            .DisableAntiforgery()
            .AllowAnonymous();

        return app;
    }
}
