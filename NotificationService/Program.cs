using Clinic;
using Microsoft.AspNetCore.SignalR;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddHostedService<NotificationConsumer>();
var app = builder.Build();
app.MapHub<QueueHub>("/hubs/queue");
app.MapGet("/live", () => Results.Ok());
app.Run();

sealed class QueueHub : Hub
{
    public async Task Watch(int doctorId, string date)
    {
        if (doctorId < 1 || !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _)) throw new HubException("Bác sĩ hoặc ngày không hợp lệ.");
        var group = QueueChanged.Group(doctorId, date);
        if (Context.Items["group"] is string previous && previous != group)
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, previous);
        await Groups.AddToGroupAsync(Context.ConnectionId, group);
        Context.Items["group"] = group;
    }
}

sealed class NotificationConsumer(IConfiguration config, ILogger<NotificationConsumer> log, IHubContext<QueueHub> hub)
    : RabbitConsumer<QueueChanged>(config, log, Bus.Events)
{
    protected override async Task Handle(QueueChanged evt, CancellationToken stop)
    {
        string group = QueueChanged.Group(evt.DoctorId, evt.Date);
        await hub.Clients.Group(group).SendAsync("QueueChanged", evt, stop);
        log.LogInformation("SignalR {Action} #{Number} -> {Group}", evt.Action, evt.Ticket, group);
    }
}
