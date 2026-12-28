using Dapper;
using Npgsql;

static partial class Endpoints
{
    public static async Task<IResult> Queue(int doctorId, DateOnly? date, NpgsqlDataSource db, IConfiguration config)
    {
        var day = Iso(date ?? Today);
        await using var conn = await db.OpenConnectionAsync();
        if (!await Exists(conn, doctorId)) return Missing();
        var state = await conn.QuerySingleAsync("""
            SELECT max(ticket) FILTER (WHERE status='Serving') AS serving,
                   count(*) FILTER (WHERE status='Pending') AS pending,
                   count(*) FILTER (WHERE status='Completed') AS completed,
                   COALESCE(array_agg(ticket ORDER BY ticket) FILTER (WHERE status='Waiting'),
                            ARRAY[]::int[]) AS waiting
            FROM appointments WHERE doctor_id=@doctorId AND visit_date=CAST(@day AS date)
            """, new { doctorId, day });
        return Results.Ok(new { doctorId, date = day, state.serving, state.pending, state.completed,
            state.waiting, allowFuture = config.GetValue<bool>("AllowFutureService") });
    }
}
