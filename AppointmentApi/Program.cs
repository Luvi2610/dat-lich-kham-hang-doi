using Clinic;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Clinic")!));
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddProblemDetails();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var app = builder.Build();

app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    await next();
    app.Logger.LogInformation("{Method} {Route} -> {Status}", context.Request.Method,
        (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText, context.Response.StatusCode);
});

app.MapGet("/doctors", Endpoints.Doctors);

app.MapGet("/doctors/{id:int}/slots", Endpoints.Slots);
app.MapPost("/appointments", Endpoints.Book);
app.MapGet("/appointments/{id:guid}", Endpoints.Appointment);
app.MapDelete("/appointments/{id:guid}", Endpoints.Cancel);
app.MapGet("/queues/{doctorId:int}", Endpoints.Queue);
app.MapPost("/queues/{doctorId:int}/next", Endpoints.Next);
app.MapPost("/queues/{doctorId:int}/complete", Endpoints.Complete);
app.Run();

static partial class Endpoints
{
    static IResult Invalid(string message) => Results.BadRequest(new { message });
    static IResult Missing() => Results.NotFound(new { message = "Không tìm thấy bác sĩ hoặc lịch hẹn." });
    static IResult Conflict(string message) => Results.Conflict(new { message });
}
