using Clinic;
using Dapper;
using Npgsql;

static partial class Endpoints
{
    static IResult? CheckStaff(HttpRequest request, IConfiguration config, DateOnly day)
    {
        var key = config["StaffKey"];
        if (string.IsNullOrWhiteSpace(key) || request.Headers["X-Staff-Key"].ToString() != key)
            return Results.Json(new { message = "Mã nhân viên không đúng." }, statusCode: 401);
        if (!ValidDate(day) || (day != Today && !config.GetValue<bool>("AllowFutureService")))
            return Invalid("Ngày đã chọn không được phép điều hành.");
        return null;
    }

    public static async Task<IResult> Next(int doctorId, DateOnly? date, HttpRequest request,
        IConfiguration config, NpgsqlDataSource db)
    {
        var day = date ?? Today;
        if (CheckStaff(request, config, day) is { } error) return error;
        var args = new { doctorId, day = Iso(day) };
        await using var conn = await db.OpenConnectionAsync();
        if (!await Exists(conn, doctorId)) return Missing();
        await using var tx = await conn.BeginTransactionAsync();
        await QueueStore.Lock(tx, doctorId, args.day);
        if (await conn.ExecuteScalarAsync<bool>("""
            SELECT EXISTS(SELECT 1 FROM appointments WHERE doctor_id=@doctorId
            AND visit_date=CAST(@day AS date) AND status='Serving')
            """, args, tx)) return Conflict("Hãy hoàn tất lượt khám hiện tại trước khi gọi số mới.");
        int? ticket = await conn.QuerySingleOrDefaultAsync<int?>("""
            UPDATE appointments SET status='Serving' WHERE id=(
                SELECT id FROM appointments WHERE doctor_id=@doctorId AND visit_date=CAST(@day AS date)
                AND status='Waiting' ORDER BY ticket LIMIT 1)
            RETURNING ticket
            """, args, tx);
        if (ticket is null) return Conflict("Chưa có người chờ khám.");
        await Bus.Notify(tx, doctorId, args.day, "Serving", ticket);
        await tx.CommitAsync();
        return Results.Ok(new { ticket, status = "Serving" });
    }
}
