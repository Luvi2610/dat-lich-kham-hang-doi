using Dapper;
using Npgsql;

static partial class Endpoints
{
    public static async Task<IResult> Doctors(string? q, NpgsqlDataSource db)
    {
        await using var conn = await db.OpenConnectionAsync();
        var doctors = await conn.QueryAsync("""
            SELECT id, name, specialty, room, capacity FROM doctors
            WHERE concat_ws(' ', name, specialty, room) ILIKE @filter ORDER BY id
            """, new { filter = $"%{q?.Trim()}%" });
        return Results.Ok(doctors);
    }
}
