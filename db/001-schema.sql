CREATE TABLE doctors (
    id int PRIMARY KEY,
    name text NOT NULL,
    specialty text NOT NULL,
    room text NOT NULL UNIQUE,
    capacity int NOT NULL CHECK (capacity > 0)
);
INSERT INTO doctors VALUES
 (1, 'Nguyễn Minh Anh', 'Nội tổng quát', '101', 4),
 (2, 'Trần Hoàng Nam', 'Tim mạch', '102', 3),
 (3, 'Lê Thu Hà', 'Nhi khoa', '201', 4),
 (4, 'Phạm Quốc Huy', 'Tai Mũi Họng', '202', 3),
 (5, 'Vũ Ngọc Lan', 'Da liễu', '203', 3),
 (6, 'Đỗ Quang Minh', 'Cơ xương khớp', '301', 4);

CREATE TABLE queues (
    doctor_id int REFERENCES doctors,
    visit_date date NOT NULL,
    last_number int NOT NULL DEFAULT 0 CHECK(last_number >= 0),
    PRIMARY KEY (doctor_id, visit_date)
);

-- Mỗi lượt lưu thông tin bệnh nhân tại thời điểm đặt lịch.
CREATE TABLE appointments (
    id uuid PRIMARY KEY,
    patient_name text NOT NULL,
    phone varchar(10) NOT NULL,
    doctor_id int NOT NULL,
    visit_date date NOT NULL,
    slot time NOT NULL,
    ticket int CHECK(ticket > 0),
    status text NOT NULL CHECK(status IN ('Pending','Waiting','Serving','Completed','Cancelled')),
    created_at timestamptz NOT NULL DEFAULT now(),
    FOREIGN KEY (doctor_id, visit_date) REFERENCES queues,
    UNIQUE (doctor_id, visit_date, ticket),
    CHECK (status = 'Cancelled' OR (status = 'Pending') = (ticket IS NULL))
);
CREATE UNIQUE INDEX one_serving ON appointments (doctor_id, visit_date) WHERE status='Serving';
CREATE UNIQUE INDEX one_active_booking ON appointments (doctor_id, visit_date, phone)
    WHERE status IN ('Pending','Waiting','Serving');
CREATE INDEX occupancy ON appointments (doctor_id, visit_date, slot) WHERE status <> 'Cancelled';

-- Chỉ xóa bản ghi sau khi broker xác nhận đã nhận thông điệp.
CREATE TABLE outbox (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    destination text NOT NULL,
    payload text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);

-- Lịch mẫu dùng giờ Việt Nam. Mỗi ca chia thành các khung 30 phút.
CREATE VIEW schedule AS
SELECT d.id AS doctor_id, d.capacity, t::time AS slot
FROM doctors d CROSS JOIN generate_series(timestamp '2000-01-01 07:00',
     timestamp '2000-01-01 19:30', interval '30 minutes') AS t
WHERE t::time < time '11:30' OR t::time >= time '13:30';
