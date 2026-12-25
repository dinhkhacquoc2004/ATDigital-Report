-- Gỡ dữ liệu thử Winding_2 đã thêm bằng test-winding2-20261120.sql (trả các ô về trống).
BEGIN;
UPDATE public."Meas_132" m
SET "Substation_Level_110kV_Bay132_F90T_Meas_Winding_2_Temperature" = NULL
FROM public._test_w2_backup b
WHERE m."UTCTimestamp_Ticks" = b.ticks;
DROP TABLE public._test_w2_backup;
COMMIT;
