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
builder.Services.AddScoped<ReadQueryHandler>();
builder.Services.AddAdminAuth(builder.Configuration);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapAuthEndpoints();
app.MapPunchEndpoints();
app.MapCorrectionEndpoints();
app.MapImportEndpoints();
app.MapReadEndpoints();

app.Run();

public partial class Program;
