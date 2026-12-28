using Dapper;
using Npgsql;
using System.Globalization;

static partial class Endpoints
{
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);
    static DateOnly Today => DateOnly.FromDateTime(Now);
    static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static bool ValidDate(DateOnly date) => date >= Today && date < Today.AddDays(14);
    static Task<bool> Exists(NpgsqlConnection conn, int id) => conn.ExecuteScalarAsync<bool>(
        "SELECT EXISTS(SELECT 1 FROM doctors WHERE id=@id)", new { id });

    public static async Task<IResult> Slots(int id, DateOnly? date, NpgsqlDataSource db)
    {
        var day = date ?? Today;
        if (!ValidDate(day)) return Invalid("Chọn ngày trong vòng 14 ngày kể từ hôm nay.");
        await using var conn = await db.OpenConnectionAsync();
        if (!await Exists(conn, id)) return Missing();
        var slots = await conn.QueryAsync("""
            SELECT to_char(s.slot, 'HH24:MI') AS time, s.capacity,
                   s.capacity - count(a.id)::int AS remaining
            FROM schedule s
            LEFT JOIN appointments a ON a.doctor_id=s.doctor_id AND a.slot=s.slot
                 AND a.visit_date=CAST(@day AS date) AND a.status <> 'Cancelled'
            WHERE s.doctor_id=@id AND (CAST(@day AS date) + s.slot) > (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')
            GROUP BY s.slot, s.capacity ORDER BY s.slot
            """, new { id, day = Iso(day) });
        return Results.Ok(new { doctorId = id, date = Iso(day), slots });
    }
}
