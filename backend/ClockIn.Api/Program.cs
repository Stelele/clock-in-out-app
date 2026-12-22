using ClockIn.Api.Api;
using ClockIn.Api.Data;
using ClockIn.Api.Projections;
using Microsoft.EntityFrameworkCore;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Data Source=clockin.db";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<EventStoreService>();
builder.Services.AddScoped<Projectors>();
builder.Services.AddScoped<PunchCommandHandler>();
builder.Services.AddScoped<CorrectionCommandHandler>();
builder.Services.AddScoped<StaffImportHandler>();
builder.Services.AddScoped<StaffCommandHandler>();
builder.Services.AddScoped<ReadQueryHandler>();
builder.Services.AddOpenApi();
// Pilot-only: permissive CORS so the local kiosk/admin frontend can call the API.
// Tighten to the deployed frontend origin(s) before production.
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .AllowAnyOrigin()
        .AllowAnyMethod()
        .AllowAnyHeader());
});
builder.Services.AddAdminAuth(builder.Configuration);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    await DatabaseSchema.EnsureSchoolTimeZoneColumnAsync(db);
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();

app.MapGet("/health", () => Results.Ok(new HealthResponse("ok")))
    .Produces<HealthResponse>(StatusCodes.Status200OK);

app.MapAuthEndpoints();
app.MapPunchEndpoints();
app.MapCorrectionEndpoints();
app.MapImportEndpoints();
app.MapStaffEndpoints();
app.MapReadEndpoints();

app.Run();

public sealed record HealthResponse(string Status);

public partial class Program;
