-- Thêm dữ liệu THỬ cho nhiệt độ cuộn dây 2 (phía 22 kV) trên TOÀN BỘ bảng Meas_132.
-- Chỉ điền các dòng đang TRỐNG Winding_2 và có Winding_1; dữ liệu thật (khoảng 40 nghìn dòng) không bị ghi đè.
-- Giá trị thử = Winding_1 + khoảng 3..5 °C. Dòng đã sửa được lưu ở public._test_w2_backup để gỡ bằng undo-test-winding2.sql.
-- Chạy trên database meas_vpl2_1 (pgAdmin > Query Tool), chạy cả file một lần.

-- 0) Xem trước số dòng sẽ được điền
SELECT count(*) AS se_dien
FROM public."Meas_132"
WHERE "Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" IS NOT NULL
  AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" IS NULL;

BEGIN;
CREATE TABLE IF NOT EXISTS public._test_w2_backup (ticks bigint PRIMARY KEY);

WITH changed AS (
  UPDATE public."Meas_132"
  SET "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" =
      round(("Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature"
             + 4 + sin("UTCTimestamp_Ticks" / 36000000000.0))::numeric, 1)
  WHERE "Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" IS NOT NULL
    AND "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" IS NULL
  RETURNING "UTCTimestamp_Ticks"
)
INSERT INTO public._test_w2_backup SELECT "UTCTimestamp_Ticks" FROM changed ON CONFLICT DO NOTHING;
COMMIT;

SELECT count(*) AS da_dien FROM public._test_w2_backup;
