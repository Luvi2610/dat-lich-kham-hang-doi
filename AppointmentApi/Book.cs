using System.Globalization;
using System.Text.RegularExpressions;
using Clinic;
using Dapper;
using Npgsql;

record Booking(int DoctorId, DateOnly Date, string? Time, string? PatientName, string? Phone);

static partial class Endpoints
{
    public static async Task<IResult> Book(Booking booking, NpgsqlDataSource db)
    {
        var name = booking.PatientName?.Trim() ?? "";
        var phone = booking.Phone?.Trim() ?? "";
        if (name.Length is < 2 or > 80 || name.Any(char.IsControl))
            return Invalid("Nhập họ tên từ 2 đến 80 ký tự.");
        if (!Regex.IsMatch(phone, "^0[0-9]{9}$"))
            return Invalid("Số điện thoại phải có 10 chữ số và bắt đầu bằng 0.");
        if (!ValidDate(booking.Date) || !TimeOnly.TryParseExact(booking.Time, "HH:mm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var slot))
            return Invalid("Ngày khám hoặc giờ khám không hợp lệ.");

        int doctorId = booking.DoctorId;
        string date = Iso(booking.Date);
        await using var conn = await db.OpenConnectionAsync();
        if (!await Exists(conn, doctorId)) return Missing();
        await using var tx = await conn.BeginTransactionAsync();
        await QueueStore.Lock(tx, doctorId, date);
        if (booking.Date.ToDateTime(slot) <= Now) return Invalid("Khung giờ đã qua.");
        var id = Guid.NewGuid();
        var args = new { id, name, phone, doctorId, date, time = booking.Time };
        int? remaining = await conn.QuerySingleOrDefaultAsync<int?>("""
            SELECT capacity - (SELECT count(*)::int FROM appointments
                WHERE doctor_id=@doctorId AND visit_date=CAST(@date AS date)
                AND slot=CAST(@time AS time) AND status<>'Cancelled')
            FROM schedule WHERE doctor_id=@doctorId AND slot=CAST(@time AS time)
            """, args, tx);
        if (remaining is null) return Invalid("Giờ khám không có trong lịch làm việc.");
        if (remaining <= 0) return Conflict("Khung giờ đã hết chỗ. Vui lòng chọn giờ khác.");
        int inserted = await conn.ExecuteAsync("""
            INSERT INTO appointments(id, patient_name, phone, doctor_id, visit_date, slot, status)
            VALUES (@id, @name, @phone, @doctorId, CAST(@date AS date), CAST(@time AS time), 'Pending')
            ON CONFLICT DO NOTHING
            """, args, tx);
        if (inserted == 0) return Conflict("Số điện thoại này đã có lịch với bác sĩ trong ngày.");
        await Bus.Enqueue(tx, Bus.Requests, new IssueTicket(id));
        await Bus.Notify(tx, doctorId, date, "Booked", null);
        await tx.CommitAsync();
        return Results.Accepted($"/appointments/{id}", new { id, status = "Pending" });
    }
}
