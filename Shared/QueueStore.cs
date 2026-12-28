using Dapper;
using Npgsql;

namespace Clinic;

public static class QueueStore
{
    // Cùng thứ tự khóa cho đặt lịch, hủy, cấp số và gọi lượt.
    public static async Task Lock(NpgsqlTransaction tx, int doctorId, string date)
    {
        var args = new { doctorId, date };
        await tx.Connection!.ExecuteAsync("""
            INSERT INTO queues(doctor_id,visit_date) VALUES(@doctorId,CAST(@date AS date))
            ON CONFLICT DO NOTHING
            """, args, tx);
        await tx.Connection!.QuerySingleAsync<int>("""
            SELECT last_number FROM queues WHERE doctor_id=@doctorId AND visit_date=CAST(@date AS date)
            FOR UPDATE
            """, args, tx);
    }

    public static Task<QueueKey?> FindKey(NpgsqlTransaction tx, Guid id) =>
        tx.Connection!.QuerySingleOrDefaultAsync<QueueKey>("""
            SELECT doctor_id AS DoctorId, to_char(visit_date,'YYYY-MM-DD') AS Date
            FROM appointments WHERE id=@id
            """, new { id }, tx);
}

public sealed record QueueKey(int DoctorId, string Date);
