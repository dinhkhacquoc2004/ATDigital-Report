-- Read-only Data Quality calculation. Parameters contain exact filter IDs/names.
-- Equipment coverage and the asset population are kept separate: one asset_info
-- can occur in multiple equipment tables, while the status donut counts it once.
WITH classes(asset_class,class_order) AS (
  VALUES ('Transformer',1),('Circuit Breaker',2),('Current Transformer (CT)',3),
    ('Voltage Transformer (VT)',4),('Disconnector',5),('Surge Arrester',6),('Bushing',7)
), equipment AS (
  SELECT 'Transformer'::text asset_class, 1 class_order, t.id, t.asset_info_id, NULL::text fallback_phase,
    jsonb_build_object(
      'Vector Group', NULLIF(BTRIM(t.vector_group),'') IS NOT NULL,
      'Voltage Ratio', EXISTS(SELECT 1 FROM public.voltage_rating r WHERE r.transformer_id=t.id AND r.voltage_l_l IS NOT NULL),
      'Rated Power', EXISTS(SELECT 1 FROM public.power_rating r WHERE r.transformer_id=t.id AND r.rated_power IS NOT NULL),
      'Uk%', EXISTS(SELECT 1 FROM public.short_circuit_impedance r WHERE r.transformer_id=t.id AND r.impedance IS NOT NULL),
      'Number of Taps', EXISTS(SELECT 1 FROM public.tap_changer r WHERE r.transformer_id=t.id AND r.tap_number IS NOT NULL),
      'Tap voltage', EXISTS(SELECT 1 FROM public.tap_changer r JOIN public.tap_changer_voltage v ON v.tap_changer_id=r.id WHERE r.transformer_id=t.id AND v.voltage IS NOT NULL),
      'Rated frequency', t.rated_frequency IS NOT NULL) coverage
  FROM public.transformer t
  UNION ALL
  SELECT 'Circuit Breaker',2,t.id,t.asset_info_id,NULL,
    jsonb_build_object(
      'Rated voltage L-L',EXISTS(SELECT 1 FROM public.circuit_breaker_rating r WHERE r.circuit_breaker_id=t.id AND r.rated_voltage_l_l IS NOT NULL),
      'Rated current',EXISTS(SELECT 1 FROM public.circuit_breaker_rating r WHERE r.circuit_breaker_id=t.id AND r.rated_current IS NOT NULL),
      'Rated short-circuit breaking current',EXISTS(SELECT 1 FROM public.circuit_breaker_rating r WHERE r.circuit_breaker_id=t.id AND r.rated_short_circuit_breaking_current IS NOT NULL),
      'Interrupting duty cycle',EXISTS(SELECT 1 FROM public.circuit_breaker_rating r WHERE r.circuit_breaker_id=t.id AND NULLIF(BTRIM(r.interrupting_duty_cycle),'') IS NOT NULL),
      'Interrupting medium',NULLIF(BTRIM(t.interrupting_medium),'') IS NOT NULL,
      'Number of phases',t.number_of_phases IS NOT NULL)
  FROM public.circuit_breaker t
  UNION ALL
  SELECT 'Current Transformer (CT)',3,t.id,t.asset_info_id,t.phase,
    jsonb_build_object('Standard',NULLIF(BTRIM(t.standard),'') IS NOT NULL,
      'Primary windings',t.primary_winding IS NOT NULL,
      'Tap configuration',EXISTS(SELECT 1 FROM public.current_transformer_tap r WHERE r.current_transformer_id=t.id AND r.ipn IS NOT NULL AND r.isn IS NOT NULL),
      'Number of cores',t.number_core IS NOT NULL)
  FROM public.current_transformer t
  UNION ALL
  SELECT 'Voltage Transformer (VT)',4,t.id,t.asset_info_id,t.phase,
    jsonb_build_object('Standard',NULLIF(BTRIM(t.standard),'') IS NOT NULL,
      'Upr',COALESCE(t.upr_value,t.rated_votage_value) IS NOT NULL,
      'Windings configuration',EXISTS(SELECT 1 FROM public.voltage_transformer_configuration r WHERE r.voltage_transformer_id=t.id AND r.usr_value IS NOT NULL),
      'Rated frequency',t.rated_frequency IS NOT NULL)
  FROM public.voltage_transformer t
  UNION ALL
  SELECT 'Disconnector',5,t.id,t.asset_info_id,NULL,
    jsonb_build_object('Rated voltage',t.rated_voltage IS NOT NULL,'Rated current',t.rated_current IS NOT NULL,'Rated frequency',t.rated_frequency IS NOT NULL)
  FROM public.disconnector t
  UNION ALL
  SELECT 'Surge Arrester',6,t.id,t.asset_info_id,NULL,
    jsonb_build_object(
      'Rated voltage Ur',EXISTS(SELECT 1 FROM public.surge_arrester_rating r WHERE r.surge_arrester_id=t.id AND r.rated_voltage IS NOT NULL),
      'Continuous operating voltage Uc',EXISTS(SELECT 1 FROM public.surge_arrester_rating r WHERE r.surge_arrester_id=t.id AND r.continous_operating_voltage IS NOT NULL),
      'Short time withstand current',EXISTS(SELECT 1 FROM public.surge_arrester_rating r WHERE r.surge_arrester_id=t.id AND r.short_time_withstand_current IS NOT NULL),
      'Unit count',t.unit_count IS NOT NULL)
  FROM public.surge_arrester t
  UNION ALL
  SELECT 'Bushing',7,t.id,t.asset_info_id,NULL,
    jsonb_build_object('Insulation type',NULLIF(BTRIM(t.insul_type),'') IS NOT NULL,
      'Max. voltage',t.max_system_voltage IS NOT NULL,'Rated current',t.rated_current IS NOT NULL,
      'Insul. level L-L',t.insul_level_ll_l IS NOT NULL,'Cap (C1)',t.cap_c1 IS NOT NULL,
      'DF (C1)',t.df_c1 IS NOT NULL,'Rated frequency',t.rated_frequency IS NOT NULL)
  FROM public.bushing t
),
-- Match the original report's direct Bay/Voltage Level/Substation ownership.
-- Child equipment owned by another device has no organisation/voltage choice.
asset_locations AS (
  SELECT a.*,v.name voltage_level,s.id substation_id,o.id org_id,
    COALESCE(NULLIF(BTRIM(o.short_name),''),o.name) org_name,m.name manufacturer_name,
    EXISTS(SELECT 1 FROM public.asset_media am WHERE am.asset_id=a.id AND am.media_type='NAMEPLATE') has_nameplate
  FROM public.asset_info a
  LEFT JOIN public.bay b ON a.owner_type='BAY' AND b.id=a.owner_id
  LEFT JOIN public.voltage_level v ON b.owner_type='VOLTAGE_LEVEL' AND v.id=b.owner_id
  LEFT JOIN public.substation s ON s.id=CASE WHEN a.owner_type='SUBSTATION' THEN a.owner_id WHEN b.owner_type='SUBSTATION' THEN b.owner_id ELSE v.owner_id END
  LEFT JOIN public.organisation o ON o.id=s.owner_id
  LEFT JOIN public.manufacturer m ON m.id=a.manufacturer_id
), context_assets AS (
  SELECT a.* FROM asset_locations a
  WHERE (@orgId='' OR a.org_id::text=@orgId)
    AND (@voltageLevel='' OR a.voltage_level=@voltageLevel)
    AND (@manufacturerId='' OR a.manufacturer_id::text=@manufacturerId)
    AND (@status='' OR COALESCE(a.status,-1)::text=@status)
), scoped_assets AS (
  SELECT a.* FROM context_assets a
  WHERE @assetClass='' OR EXISTS(SELECT 1 FROM equipment e WHERE e.asset_info_id=a.id AND e.asset_class=@assetClass)
), measured AS (
  SELECT a.id asset_id,e.id equipment_id,e.asset_class,e.class_order,a.substation_id,
    COALESCE(NULLIF(a.phase,''),e.fallback_phase) monitored_phase,
    e.coverage || jsonb_build_object(
      'Serial No.',a.serial_no IS NOT NULL,
      'Manufacturer',a.manufacturer_id IS NOT NULL,
      'Asset ID',NULLIF(a.appartus_id,'') IS NOT NULL,
      'Operating date',a.operation_date IS NOT NULL,
      'Phase',NULLIF(a.phase,'') IS NOT NULL,
      'Nameplate',a.has_nameplate)
      || CASE WHEN e.asset_class='Transformer' THEN jsonb_build_object('Description',a.description IS NOT NULL) ELSE '{}'::jsonb END coverage
  FROM scoped_assets a JOIN equipment e ON e.asset_info_id=a.id
  WHERE @assetClass='' OR e.asset_class=@assetClass
), common_fields(field,category,field_order) AS (
  VALUES ('Serial No.','Properties',1),('Manufacturer','Properties',2),('Asset ID','Properties',3),
    ('Operating date','Properties',4),('Phase','Properties',5),('Nameplate','Nameplate',6)
), specific_fields(asset_class,field,category,field_order) AS (
  VALUES
    ('Transformer','Vector Group','Basic Specification',7),('Transformer','Voltage Ratio','Basic Specification',8),
    ('Transformer','Rated Power','Ratings',9),('Transformer','Uk%','Basic Specification',10),
    ('Transformer','Number of Taps','Basic Specification',11),('Transformer','Tap voltage','Basic Specification',12),
    ('Transformer','Description','Others',13),('Transformer','Rated frequency','Others',14),
    ('Circuit Breaker','Rated voltage L-L','Ratings',7),('Circuit Breaker','Rated current','Ratings',8),
    ('Circuit Breaker','Rated short-circuit breaking current','Ratings',9),('Circuit Breaker','Interrupting duty cycle','Ratings',10),
    ('Circuit Breaker','Interrupting medium','Others',11),('Circuit Breaker','Number of phases','Others',12),
    ('Current Transformer (CT)','Standard','Basic Specification',7),('Current Transformer (CT)','Primary windings','Basic Specification',8),
    ('Current Transformer (CT)','Tap configuration','Basic Specification',9),('Current Transformer (CT)','Number of cores','Others',10),
    ('Voltage Transformer (VT)','Standard','Basic Specification',7),('Voltage Transformer (VT)','Upr','Basic Specification',8),
    ('Voltage Transformer (VT)','Windings configuration','Basic Specification',9),('Voltage Transformer (VT)','Rated frequency','Others',10),
    ('Disconnector','Rated voltage','Ratings',7),('Disconnector','Rated current','Ratings',8),('Disconnector','Rated frequency','Others',9),
    ('Surge Arrester','Rated voltage Ur','Ratings',7),('Surge Arrester','Continuous operating voltage Uc','Ratings',8),
    ('Surge Arrester','Short time withstand current','Ratings',9),('Surge Arrester','Unit count','Others',10),
    ('Bushing','Insulation type','Basic Specification',7),('Bushing','Max. voltage','Ratings',8),('Bushing','Rated current','Ratings',9),
    ('Bushing','Insul. level L-L','Ratings',10),('Bushing','Cap (C1)','Ratings',11),('Bushing','DF (C1)','Ratings',12),('Bushing','Rated frequency','Others',13)
), fields AS (
  SELECT c.asset_class,c.class_order,f.* FROM classes c CROSS JOIN common_fields f
  UNION ALL SELECT c.asset_class,c.class_order,f.field,f.category,f.field_order
    FROM classes c JOIN specific_fields f USING(asset_class)
), missing AS (
  SELECT f.asset_class,f.class_order,f.field,f.category,f.field_order,COUNT(m.asset_id) total,
    COUNT(*) FILTER(WHERE NOT (m.coverage->>f.field)::boolean) missing
  FROM fields f LEFT JOIN measured m USING(asset_class)
  WHERE @assetClass='' OR f.asset_class=@assetClass
  GROUP BY f.asset_class,f.class_order,f.field,f.category,f.field_order
), categories(label,sort_order) AS (
  VALUES ('Properties',1),('Nameplate',2),('Basic Specification',3),('Ratings',4),('Others',5)
), category_stats AS (
  SELECT c.label,c.sort_order,COALESCE(ROUND(100.0*SUM(m.total-m.missing)/NULLIF(SUM(m.total),0),1),0) value
  FROM categories c JOIN missing m ON m.category=c.label GROUP BY c.label,c.sort_order
), phase_groups AS (
  SELECT asset_class,substation_id,COUNT(*) FILTER(WHERE monitored_phase='A') a,
    COUNT(*) FILTER(WHERE monitored_phase='B') b,COUNT(*) FILTER(WHERE monitored_phase='C') c
  FROM measured WHERE monitored_phase IN ('A','B','C') GROUP BY asset_class,substation_id
), phase_classes AS (
  SELECT asset_class,SUM(a) a,SUM(b) b,SUM(c) c FROM phase_groups GROUP BY asset_class
), status_stats AS (
  SELECT COALESCE(status,-1) value,CASE COALESCE(status,-1) WHEN 2 THEN 'In Operation' WHEN 0 THEN 'Out of Operation' ELSE 'Unknown' END label,COUNT(*) count
  FROM scoped_assets GROUP BY COALESCE(status,-1)
), status_options AS (
  SELECT COALESCE(status,-1) value,CASE COALESCE(status,-1) WHEN 2 THEN 'In Operation' WHEN 0 THEN 'Out of Operation' ELSE 'Unknown' END label,COUNT(*) count
  FROM context_assets a
  GROUP BY COALESCE(status,-1)
), organisation_options AS (
  SELECT org_id::text value,org_name label,COUNT(*) count FROM context_assets WHERE org_id IS NOT NULL GROUP BY org_id,org_name
), voltage_options AS (
  SELECT voltage_level value,voltage_level label,COUNT(*) count FROM context_assets WHERE NULLIF(BTRIM(voltage_level),'') IS NOT NULL GROUP BY voltage_level
), manufacturer_options AS (
  SELECT manufacturer_id::text value,manufacturer_name label,COUNT(*) count FROM context_assets WHERE manufacturer_id IS NOT NULL AND manufacturer_name IS NOT NULL GROUP BY manufacturer_id,manufacturer_name
), class_options AS (
  SELECT c.asset_class value,c.asset_class label,c.class_order,COUNT(a.id) count
  FROM classes c
  LEFT JOIN equipment e USING(asset_class,class_order)
  LEFT JOIN context_assets a ON a.id=e.asset_info_id
  GROUP BY c.asset_class,c.class_order
)
SELECT jsonb_build_object(
  'filters',jsonb_build_object(
    'organisations',COALESCE((SELECT jsonb_agg(jsonb_build_object('value',value,'label',label,'count',count) ORDER BY count DESC,label) FROM organisation_options),'[]'::jsonb),
    'voltageLevels',COALESCE((SELECT jsonb_agg(jsonb_build_object('value',value,'label',label,'count',count) ORDER BY count DESC,label) FROM voltage_options),'[]'::jsonb),
    'manufacturers',COALESCE((SELECT jsonb_agg(jsonb_build_object('value',value,'label',label,'count',count) ORDER BY count DESC,label) FROM manufacturer_options),'[]'::jsonb),
    'assetClasses',COALESCE((SELECT jsonb_agg(jsonb_build_object('value',value,'label',label,'count',count) ORDER BY class_order) FROM class_options),'[]'::jsonb),
    'statuses',COALESCE((SELECT jsonb_agg(jsonb_build_object('value',value::text,'label',label,'count',count) ORDER BY count DESC,label) FROM status_options),'[]'::jsonb)),
  'dataQuality',jsonb_build_object(
    'cards',jsonb_build_object(
      'overallCompletenessPct',COALESCE((SELECT ROUND(100.0*SUM(total-missing)/NULLIF(SUM(total),0),1) FROM missing),0),
      'assetsWithMissingFields',(SELECT COUNT(*) FROM measured WHERE EXISTS(SELECT 1 FROM jsonb_each(coverage) f WHERE f.value='false'::jsonb)),
      'missingNameplates',(SELECT COUNT(*) FROM scoped_assets WHERE NOT has_nameplate),
      'phaseMonitoredAssets',COALESCE((SELECT SUM(a+b+c) FROM phase_groups),0),
      'balancedGroupsPct',COALESCE((SELECT ROUND(100.0*COUNT(*) FILTER(WHERE a=b AND b=c)/NULLIF(COUNT(*),0),1) FROM phase_groups),0),
      'phaseMismatches',(SELECT COUNT(*) FROM phase_groups WHERE a<>b OR b<>c)),
    'completenessByCategory',(SELECT jsonb_agg(jsonb_build_object('label',label,'value',value) ORDER BY sort_order) FROM category_stats),
    'statusDistribution',COALESCE((SELECT jsonb_agg(jsonb_build_object('label',label,'value',count) ORDER BY count DESC,label) FROM status_stats),'[]'::jsonb),
    'phaseBalance',COALESCE((SELECT jsonb_agg(jsonb_build_object('assetClass',asset_class,'phaseA',a,'phaseB',b,'phaseC',c,'status',CASE WHEN a=b AND b=c THEN 'Balanced' ELSE 'Mismatch' END) ORDER BY asset_class) FROM phase_classes),'[]'::jsonb),
    'missingKeyFields',COALESCE((SELECT jsonb_agg(jsonb_build_object('assetClass',asset_class,'field',field,'category',category,'missing',missing,'total',total,'missingPct',COALESCE(ROUND(100.0*missing/NULLIF(total,0),1),0)) ORDER BY class_order,field_order) FROM missing),'[]'::jsonb)
  )
)::text;
