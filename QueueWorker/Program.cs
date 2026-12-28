using Clinic;
using Dapper;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Clinic")!));
builder.Services.AddHostedService<TicketWorker>();
builder.Services.AddHostedService<OutboxPublisher>();
await builder.Build().RunAsync();

sealed class TicketWorker(IConfiguration config, ILogger<TicketWorker> log, NpgsqlDataSource db)
    : RabbitConsumer<IssueTicket>(config, log, Bus.Requests)
{
    protected override async Task Handle(IssueTicket message, CancellationToken stop)
    {
        await using var conn = await db.OpenConnectionAsync(stop);
        await using var tx = await conn.BeginTransactionAsync(stop);
        var id = message.AppointmentId;
        var key = await QueueStore.FindKey(tx, id);
        if (key is null) return;
        await QueueStore.Lock(tx, key.DoctorId, key.Date);

        // Sau khi lấy khóa, kiểm tra lại để bỏ qua lệnh giao trùng và lịch đã hủy.
        if (!await conn.ExecuteScalarAsync<bool>(
            "SELECT status='Pending' FROM appointments WHERE id=@id", new { id }, tx)) return;

        int ticket = await conn.QuerySingleAsync<int>("""
            UPDATE queues SET last_number=last_number+1
            WHERE doctor_id=@DoctorId AND visit_date=CAST(@Date AS date)
            RETURNING last_number
            """, key, tx);
        await conn.ExecuteAsync("UPDATE appointments SET ticket=@ticket, status='Waiting' WHERE id=@id",
            new { id, ticket }, tx);
        await Bus.Notify(tx, key.DoctorId, key.Date, "Issued", ticket);
        await tx.CommitAsync(stop);
        log.LogInformation("Issued #{Number} for doctor {Doctor} on {Date}", ticket, key.DoctorId, key.Date);
    }
}
