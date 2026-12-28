# Đề 09 · Hệ thống đặt lịch khám và hàng đợi

Ứng dụng cho học phần **Phát triển ứng dụng phân tán**. Bệnh nhân chọn bác sĩ và giờ khám, nhận số bất đồng bộ rồi theo dõi hàng đợi. Nhân viên gọi số và kết thúc lượt khám theo từng phòng.

## Chạy trên máy cá nhân

Cần Docker Desktop ở chế độ Linux containers và Docker Compose. Lần đầu cần mạng để tải image và gói NuGet. Trên Windows, mở **Chay.cmd** trong thư mục dự án. Để chạy bằng lệnh từ bản sao mới, dùng:

```sh
git clone https://github.com/Luvi2610/dat-lich-kham-hang-doi.git
cd dat-lich-kham-hang-doi
docker compose up -d --build
docker compose ps
```

Mở [trang đặt lịch](http://127.0.0.1:8099). Chờ PostgreSQL và RabbitMQ sẵn sàng. Nếu cần biên dịch riêng ba dịch vụ trên máy, cài .NET SDK 10 và chạy `dotnet build DatLichKham.slnx -c Release`.

### Trình diễn bằng hai tab

1. Ở tab bệnh nhân, tìm **phòng 102**, chọn ngày và khung giờ còn chỗ. Nhập tên giả và số điện thoại gồm 10 chữ số, bắt đầu bằng 0. Xác nhận và sao chép mã hẹn. Nếu đã hết giờ khám, chọn ngày mai.
2. Giữ tab phiếu hẹn mở. Mở [Điều hành](http://127.0.0.1:8099/#staff) ở tab khác, chọn đúng bác sĩ và ngày như trên. Nhập mã mẫu **phongkham09**.
3. Bấm **Gọi số tiếp theo**. Phiếu đầu hàng chuyển sang **Đang khám**. Bấm **Hoàn tất lượt khám** và kiểm tra lại phiếu.
4. Đặt một lịch khác, vào **Phiếu hẹn**, dán mã nếu cần và chọn **Hủy lịch**. Kiểm tra khung giờ đã được trả chỗ.
5. Xem luồng thông điệp bằng `docker compose logs -f api worker notification`. Dùng Ctrl+C để thoát chế độ theo dõi log.

Dừng bằng `docker compose down`. Dữ liệu nằm trong hai volume, lần tiếp theo chạy `docker compose up -d`. Tệp SQL khởi tạo chỉ chạy khi volume PostgreSQL mới. Tránh dùng cờ xóa volume nếu muốn giữ dữ liệu.

## Kiến trúc

![Kiến trúc và hướng truyền dữ liệu](docs/kien-truc.svg)

| Thành phần | Trách nhiệm |
| --- | --- |
| WebClient · web | Nginx phục vụ HTML, CSS và JavaScript. Chuyển tiếp REST đến api và /hubs/ đến notification. SignalR JS 10.0.11 có sẵn tại public/vendor. |
| AppointmentApi · api | C# .NET 10 Minimal API, kiểm tra đầu vào, khóa hàng đợi và xử lý lịch. |
| QueueWorker · worker | Đọc lệnh từ RabbitMQ, cấp số cho lịch Pending và ghi sự kiện. |
| NotificationService · notification | Đọc sự kiện và gọi QueueChanged qua SignalR cho đúng nhóm. |
| PostgreSQL · db | Lưu bác sĩ, lịch, bộ đếm và outbox. Xem db/001-schema.sql. |
| RabbitMQ · rabbitmq | Chuyển lệnh clinic.issue-ticket và sự kiện clinic.queue-changed bằng hai hàng đợi bền vững. |

Ba dịch vụ .NET có Dockerfile riêng, dùng thư viện Shared. Tên dịch vụ trong mạng Compose là tên máy chủ nội bộ. Chỉ web công bố cổng trên địa chỉ loopback.

**Giao dịch và phục hồi.** API lưu lịch Pending và lệnh vào bảng outbox trong cùng giao dịch. Bộ phát chỉ xóa bản ghi sau xác nhận của RabbitMQ. Worker khóa hàng theo bác sĩ và ngày, bỏ qua yêu cầu đã xử lý hoặc hủy, cập nhật số và ghi sự kiện trước khi ACK. Số đã hủy không tái sử dụng. Nếu broker mất kết nối, các tiến trình tự thử lại. Sự kiện có thể đến nhiều lần. Trình duyệt đọc lại trạng thái qua REST khi nhận sự kiện, sau khi kết nối lại và mỗi 15 giây.

**Quy tắc.** Mỗi bác sĩ có một phòng. Mở lịch 14 ngày kể từ hôm nay theo giờ Việt Nam, mỗi khung 30 phút có 3 hoặc 4 chỗ. Mỗi số điện thoại có tối đa một lịch đang hoạt động cho cùng bác sĩ và ngày. Khung giờ giới hạn chỗ. Thứ tự gọi dựa trên số nhỏ nhất đang chờ trong ngày, không sắp xếp lại theo giờ hẹn. Nhân viên chủ động gọi lượt. Một bác sĩ chỉ phục vụ một lượt mỗi ngày tại một thời điểm.

## API

Gốc mặc định là `http://127.0.0.1:8099`. Dùng ngày `yyyy-MM-dd`, giờ `HH:mm`. Bỏ `date` trong truy vấn để dùng hôm nay.

| Phương thức và đường dẫn | Tham số hoặc kết quả |
| --- | --- |
| GET /doctors | q tùy chọn, tìm theo tên, chuyên khoa, phòng |
| GET /doctors/{id}/slots | date, trả về slots gồm time, capacity và remaining |
| POST /appointments | JSON doctorId, date, time, patientName, phone. Trả 202 kèm id và Pending |
| GET /appointments/{id} | Mã UUID, trạng thái, số thứ tự và số người chờ phía trước |
| DELETE /appointments/{id} | Hủy Pending hoặc Waiting. Trả 204 cả khi đã hủy |
| GET /queues/{doctorId} | date, trả serving, waiting, pending, completed và allowFuture |
| POST /queues/{doctorId}/next | date và header X-Staff-Key, gọi số chờ nhỏ nhất |
| POST /queues/{doctorId}/complete | date, ticket và header X-Staff-Key, kết thúc đúng lượt |

Lỗi 400 khi dữ liệu sai, 401 khi mã điều hành sai, 404 khi không tìm thấy, 409 khi hết chỗ, trùng lịch hoặc trạng thái xung đột. Hub tại `/hubs/queue`. Gọi `Watch(doctorId, date)` để theo dõi một nhóm. Sự kiện `QueueChanged` chỉ có doctorId, date, action và ticket.

Ví dụ PowerShell tự chọn khung còn chỗ ngày mai:

```powershell
$base = 'http://127.0.0.1:8099'
$day = (Get-Date).AddDays(1).ToString('yyyy-MM-dd')
$slots = (Invoke-RestMethod "$base/doctors/1/slots?date=$day").slots
$time = ($slots | Where-Object remaining -GT 0 | Select-Object -First 1).time
$body = @{doctorId=1; date=$day; time=$time; patientName='Khach mau'; phone='0900000000'} | ConvertTo-Json
$a = Invoke-RestMethod "$base/appointments" -Method Post -ContentType application/json -Body $body
Invoke-RestMethod "$base/appointments/$($a.id)"
Invoke-RestMethod "$base/queues/1?date=$day"
```

## Cấu hình

Sao chép `.env.example` thành `.env` trước khi khởi tạo để đổi WEB_PORT, STAFF_KEY, tài khoản PostgreSQL và RabbitMQ. Sau đó chạy lại Compose. Nếu thay thông tin tài khoản khi volume đã tồn tại, phải cập nhật cả tài khoản trong dịch vụ tương ứng. Các địa chỉ nội bộ và cổng dịch vụ nằm trong docker-compose.yml.

**Giới hạn bản học tập.** Mặc định ALLOW_FUTURE_SERVICE=true để giảng viên có thể thử với ngày mai ngoài giờ khám. Đặt false để chỉ cho gọi lượt trong ngày. Dùng dữ liệu giả. Mã nhân viên chung và mã UUID để tra cứu, hủy lịch chỉ phù hợp với bản chạy cục bộ. Không triển khai công khai với cấu hình mẫu.

## Kiểm thử tích hợp và khôi phục

Cần Node.js 22 trở lên cho hai bài thử, không cần cài gói npm. Mở **PowerShell riêng** tại thư mục dự án. Dùng dự án Compose thử có volume độc lập và cổng 18099. Chờ hai dịch vụ có kiểm tra sức khỏe báo healthy, sau đó chạy lần lượt:

```powershell
$env:WEB_PORT = '18099'
$env:ALLOW_FUTURE_SERVICE = 'true'
$env:STAFF_KEY = 'phongkham09'
docker compose -p datlichkham09test up -d --build --wait
node tests/integration.mjs
node tests/recovery.mjs
docker compose -p datlichkham09test down
```

Bài thứ nhất gửi 12 yêu cầu vào một khung 3 chỗ, thử hai lệnh gọi song song và kiểm tra hai nhóm SignalR. Bài thứ hai tạm dừng worker rồi RabbitMQ của **datlichkham09test** và xác minh lệnh chờ được xử lý khi khởi động lại. Chỉ chạy trên bộ dữ liệu thử. Nếu cấu hình khác mặc định, giữ cùng STAFF_KEY cho API và tiến trình Node.

Nếu trang chưa tải được, kiểm tra `docker compose ps` và `docker compose logs --tail 50`. Nếu cổng 8099 bị chiếm, đổi WEB_PORT trong .env, chạy lại Compose và dùng cổng mới.
