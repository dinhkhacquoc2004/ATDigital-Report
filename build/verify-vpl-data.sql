-- Run with the read-only vpl_reader account. No objects or data are modified.
SELECT '132' AS bay, count(*) AS rows,
 to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS first_vn,
 to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS last_vn FROM "Meas_132"
UNION ALL SELECT '402',count(*),to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Meas_402"
UNION ALL SELECT '432',count(*),to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Meas_432"
UNION ALL SELECT '472',count(*),to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Meas_472"
UNION ALL SELECT '474',count(*),to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Meas_474"
UNION ALL SELECT 'TUC42',count(*),to_timestamp((min("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("UTCTimestamp_Ticks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Meas_TUC42"
UNION ALL SELECT 'Annotations',count(*),to_timestamp((min("DateTimeUTCTicks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh',to_timestamp((max("DateTimeUTCTicks")-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' FROM "Annotations";

SELECT to_timestamp(("UTCTimestamp_Ticks"-621355968000000000)/1e7) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS ts_local,
 "LogType", "Substation_Level_110kV_Bay132_F90T_Meas_Oil_Temperature" AS oil,
 "Substation_Level_110kV_Bay132_F90T_Meas_Winding_1_Temperature" AS wind
FROM "Meas_132" WHERE "UTCTimestamp_Ticks" >= 639217188530000000 AND "UTCTimestamp_Ticks" < 639217188540000000;

EXPLAIN SELECT * FROM "Meas_132" WHERE "UTCTimestamp_Ticks" >= 639217188000000000 AND "UTCTimestamp_Ticks" < 639218052000000000;
SHOW default_transaction_read_only;
SELECT table_name,privilege_type FROM information_schema.role_table_grants WHERE grantee='vpl_reader' ORDER BY table_name;
