using Clinic;
using Dapper;
using Npgsql;

static partial class Endpoints
{
    public static async Task<IResult> Complete(int doctorId, DateOnly? date, int ticket, HttpRequest request,
        IConfiguration config, NpgsqlDataSource db)
    {
        var day = date ?? Today;
        if (CheckStaff(request, config, day) is { } error) return error;
        if (ticket <= 0) return Invalid("Số thứ tự không hợp lệ.");
        string iso = Iso(day);
        await using var conn = await db.OpenConnectionAsync();
        if (!await Exists(conn, doctorId)) return Missing();
        await using var tx = await conn.BeginTransactionAsync();
        await QueueStore.Lock(tx, doctorId, iso);
        int updated = await conn.ExecuteAsync("""
            UPDATE appointments SET status='Completed'
            WHERE doctor_id=@doctorId AND visit_date=CAST(@iso AS date)
                AND ticket=@ticket AND status='Serving'
            """, new { doctorId, iso, ticket }, tx);
        if (updated == 0) return Conflict("Lượt khám đã thay đổi. Vui lòng kiểm tra lại.");
        await Bus.Notify(tx, doctorId, iso, "Completed", ticket);
        await tx.CommitAsync();
        return Results.Ok(new { ticket, status = "Completed" });
    }
}
