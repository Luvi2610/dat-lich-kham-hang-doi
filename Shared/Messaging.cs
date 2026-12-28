using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Clinic;

public record IssueTicket(Guid AppointmentId);
public record QueueChanged(int DoctorId, string Date, string Action, int? Ticket)
{
    public static string Group(int doctorId, string date) => $"queue:{doctorId}:{date}";
}

public static class Bus
{
    public const string Requests = "clinic.issue-ticket";
    public const string Events = "clinic.queue-changed";

    public static Task Enqueue(NpgsqlTransaction tx, string destination, object message) =>
        tx.Connection!.ExecuteAsync(
            "INSERT INTO outbox(destination, payload) VALUES (@destination, @body)",
            new { destination, body = JsonSerializer.Serialize(message) }, tx);

    public static Task Notify(NpgsqlTransaction tx, int doctorId, string date, string action, int? ticket) =>
        Enqueue(tx, Events, new QueueChanged(doctorId, date, action, ticket));
}

// Mở lại kết nối và khai báo hàng đợi khi broker khởi động muộn hoặc khởi động lại.
public abstract class RabbitService(IConfiguration config, ILogger log) : BackgroundService
{
    protected ILogger Logger => log;
    protected IConfiguration Settings => config;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var factory = new ConnectionFactory
        {
            HostName = config["Rabbit:Host"] ?? throw new InvalidOperationException("Rabbit:Host"),
            Port = config.GetValue<int>("Rabbit:Port"),
            UserName = config["Rabbit:User"]!,
            Password = config["Rabbit:Password"]!,
            AutomaticRecoveryEnabled = false,
            RequestedHeartbeat = TimeSpan.FromSeconds(10)
        };
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stop);
                var options = new CreateChannelOptions(publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true);
                await using var channel = await connection.CreateChannelAsync(options, stop);
                foreach (var queue in new[] { Bus.Requests, Bus.Events })
                    await channel.QueueDeclareAsync(queue, durable: true, exclusive: false,
                        autoDelete: false, cancellationToken: stop);
                log.LogInformation("RabbitMQ connected for {Service}", GetType().Name);
                await Run(channel, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning("Retry RabbitMQ in 3s: {Error}", ex.Message); }
            await Task.Delay(3000, stop);
        }
    }

    protected abstract Task Run(IChannel channel, CancellationToken stop);
}

public sealed class OutboxPublisher(NpgsqlDataSource db, IConfiguration config, ILogger<OutboxPublisher> log)
    : RabbitService(config, log)
{
    protected override async Task Run(IChannel channel, CancellationToken stop)
    {
        while (channel.IsOpen && !stop.IsCancellationRequested)
        {
            var sent = await PublishOne(channel, stop);
            if (!sent) await Task.Delay(350, stop);
        }
    }

    private async Task<bool> PublishOne(IChannel channel, CancellationToken stop)
    {
        await using var conn = await db.OpenConnectionAsync(stop);
        await using var tx = await conn.BeginTransactionAsync(stop);
        // Hai tiến trình có thể gửi sự kiện. Chỉ API phát lệnh để giữ thứ tự yêu cầu.
        var row = await conn.QuerySingleOrDefaultAsync<Message>("""
            SELECT id, destination, payload FROM outbox
            WHERE destination = @events OR @sendRequests ORDER BY id LIMIT 1 FOR UPDATE
            """, new { events = Bus.Events, sendRequests = Settings.GetValue<bool>("SendRequests") }, tx);
        if (row is null) return false;

        var props = new BasicProperties { Persistent = true, MessageId = row.Id.ToString(), ContentType = "application/json" };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await channel.BasicPublishAsync("", row.Destination, true, props,
            System.Text.Encoding.UTF8.GetBytes(row.Payload), timeout.Token);
        await conn.ExecuteAsync("DELETE FROM outbox WHERE id=@Id", new { row.Id }, tx);
        await tx.CommitAsync(stop);
        log.LogInformation("Published message {Id} to {Destination}", row.Id, row.Destination);
        return true;
    }

    private sealed record Message(long Id, string Destination, string Payload);
}

public abstract class RabbitConsumer<T>(IConfiguration config, ILogger log, string queue) : RabbitService(config, log)
    where T : class
{
    protected abstract Task Handle(T message, CancellationToken stop);

    protected override async Task Run(IChannel channel, CancellationToken stop)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, _) => { closed.TrySetResult(); return Task.CompletedTask; };
        await channel.BasicQosAsync(0, 1, false, stop);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.UnregisteredAsync += (_, _) => { closed.TrySetResult(); return Task.CompletedTask; };
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<T>(delivery.Body.Span) ?? throw new JsonException();
                await Handle(message, stop);
                await channel.BasicAckAsync(delivery.DeliveryTag, false, stop);
            }
            catch (JsonException)
            {
                Logger.LogError("Discarding invalid JSON in {Queue}", queue);
                await channel.BasicRejectAsync(delivery.DeliveryTag, false, stop);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Will retry {Queue}: {Error}", queue, ex.Message);
                // Khi đóng channel, RabbitMQ sẽ giao lại thông điệp chưa ACK.
                closed.TrySetResult();
            }
        };
        await channel.BasicConsumeAsync(queue, false, consumer, stop);
        await closed.Task.WaitAsync(stop);
    }
}
