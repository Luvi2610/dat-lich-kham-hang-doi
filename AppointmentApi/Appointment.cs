using Dapper;
using Npgsql;

static partial class Endpoints
{
    public static async Task<IResult> Appointment(Guid id, NpgsqlDataSource db)
    {
        await using var conn = await db.OpenConnectionAsync();
        var result = await conn.QuerySingleOrDefaultAsync("""
            SELECT a.id, a.patient_name AS "patientName", a.doctor_id AS "doctorId",
                   d.name AS "doctorName", d.specialty, d.room, a.status, a.ticket,
                   to_char(a.visit_date, 'YYYY-MM-DD') AS date, to_char(a.slot,'HH24:MI') AS time,
                   CASE WHEN a.status='Waiting' THEN (
                     SELECT count(*) FROM appointments b WHERE b.doctor_id=a.doctor_id
                     AND b.visit_date=a.visit_date AND b.status='Waiting' AND b.ticket<a.ticket
                   ) END AS ahead
            FROM appointments a JOIN doctors d ON d.id=a.doctor_id WHERE a.id=@id
            """, new { id });
        return result is null ? Missing() : Results.Ok(result);
    }
}
