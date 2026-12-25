-- Điền dữ liệu THỬ cho Winding_2 ở MỌI dòng còn trống của Meas_132 (kể cả dòng không có Winding_1).
-- Có Winding_1: lấy Winding_1 + khoảng 3..5 °C. Không có: tạo giá trị 45..55 °C dao động theo giờ trong ngày.
-- Dòng đã sửa được ghi vào public._test_w2_backup; chạy undo-test-winding2.sql để gỡ.
BEGIN;
CREATE TABLE IF NOT EXISTS public._test_w2_backup (ticks bigint PRIMARY KEY);
WITH changed AS (
  UPDATE public."Meas_132"
  SET "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" = round((
        COALESCE("Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" + 4,
                 50 + 5 * sin(2 * pi() * (("UTCTimestamp_Ticks" / 10000000) % 86400) / 86400.0))
        + sin("UTCTimestamp_Ticks" / 36000000000.0))::numeric, 1)
  WHERE "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" IS NULL
  RETURNING "UTCTimestamp_Ticks"
)
INSERT INTO public._test_w2_backup SELECT "UTCTimestamp_Ticks" FROM changed ON CONFLICT DO NOTHING;
COMMIT;

SELECT count(*) AS tong,
       count("Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature") AS co_w2
FROM public."Meas_132";
