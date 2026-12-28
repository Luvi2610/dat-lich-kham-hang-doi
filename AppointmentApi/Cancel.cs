using Clinic;
using Dapper;
using Npgsql;

static partial class Endpoints
{
    public static async Task<IResult> Cancel(Guid id, NpgsqlDataSource db)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var key = await QueueStore.FindKey(tx, id);
        if (key is null) return Missing();
        await QueueStore.Lock(tx, key.DoctorId, key.Date);
        var current = await conn.QuerySingleAsync("""
            SELECT status, ticket FROM appointments WHERE id=@id
            """, new { id }, tx);
        if (current.status == "Cancelled") return Results.NoContent();
        if (current.status != "Pending" && current.status != "Waiting")
            return Conflict("Chỉ có thể hủy khi chưa bắt đầu khám.");

        await conn.ExecuteAsync("UPDATE appointments SET status='Cancelled' WHERE id=@id", new { id }, tx);
        await Bus.Notify(tx, key.DoctorId, key.Date, "Cancelled", (int?)current.ticket);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
