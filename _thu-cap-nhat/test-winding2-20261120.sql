-- Thêm dữ liệu THỬ cho nhiệt độ cuộn dây 2 (phía 22 kV) của ngăn lộ 132, ngày 20/11/2026 (giờ VN).
-- Chỉ điền vào các dòng đang TRỐNG Winding_2 và có Winding_1; dữ liệu thật không bị ghi đè.
-- Giá trị thử = Winding_1 + khoảng 3..5 °C. Danh sách dòng đã sửa được lưu ở bảng public._test_w2_backup để gỡ ra.
-- Chạy trên database meas_vpl2_1 (pgAdmin > Query Tool), chạy cả file một lần.

-- 0) Xem trước: ngày này có bao nhiêu dòng sẽ được điền
SELECT count(*) AS se_dien
FROM public."Meas_132"
WHERE "UTCTimestamp_Ticks" >= ((extract(epoch FROM timestamp '2026-11-20 00:00' AT TIME ZONE 'Asia/Ho_Chi_Minh') * 10000000)::bigint + 621355968000000000)
  AND "UTCTimestamp_Ticks" <  ((extract(epoch FROM timestamp '2026-11-21 00:00' AT TIME ZONE 'Asia/Ho_Chi_Minh') * 10000000)::bigint + 621355968000000000)
  AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" IS NOT NULL
  AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" IS NULL;

BEGIN;
CREATE TABLE IF NOT EXISTS public._test_w2_backup (ticks bigint PRIMARY KEY);

WITH changed AS (
  UPDATE public."Meas_132"
  SET "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" =
      round(("Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature"
             + 4 + sin("UTCTimestamp_Ticks" / 36000000000.0))::numeric, 1)
  WHERE "UTCTimestamp_Ticks" >= ((extract(epoch FROM timestamp '2026-11-20 00:00' AT TIME ZONE 'Asia/Ho_Chi_Minh') * 10000000)::bigint + 621355968000000000)
    AND "UTCTimestamp_Ticks" <  ((extract(epoch FROM timestamp '2026-11-21 00:00' AT TIME ZONE 'Asia/Ho_Chi_Minh') * 10000000)::bigint + 621355968000000000)
    AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" IS NOT NULL
    AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" IS NULL
  RETURNING "UTCTimestamp_Ticks"
)
INSERT INTO public._test_w2_backup SELECT "UTCTimestamp_Ticks" FROM changed ON CONFLICT DO NOTHING;
COMMIT;

SELECT count(*) AS da_dien FROM public._test_w2_backup;
