"""Deterministic Seal metadata, using the documented .srex/.scfx XML contract."""
from pathlib import Path
import uuid
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
BAYS = ['132', '402', '432', '472', '474', 'TUC42']
FIELDS = ['ua', 'ub', 'uc', 'uab', 'ubc', 'uca', 'ia', 'ib', 'ic', 'i_n', 'f', 'p', 'q', 'pf', 's', 'oil_temp', 'wind_temp']

def guid(name):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, 'vpl-report/' + name))

def add(parent, tag, value=None):
    e = ET.SubElement(parent, tag)
    if value is not None:
        e.text = str(value)
    return e

def save(root, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    ET.indent(root, space='  ')
    ET.ElementTree(root).write(path, encoding='utf-8', xml_declaration=True)

def measurement(bay, field):
    prefix = 'Substation_Level_' + ('110kV' if bay == '132' else '22kV') + '_Bay' + bay
    suffix = {'i_n': 'In', 'pf': 'PF'}.get(field, field[0].upper() + field[1:])
    if field in ('s', 'oil_temp', 'wind_temp') and bay != '132':
        return 'NULL::real'
    if field == 'oil_temp':
        return f'"{prefix}_F90T_Meas_Oil_Temperature"'
    if field == 'wind_temp':
        return f'"{prefix}_F90T_Meas_Winding_1_Temperature"'
    return f'"{prefix}_Meas_{suffix}"'

def ticks(name):
    return "((extract(epoch FROM CAST({CommonRestriction_" + name + "} AS timestamp) AT TIME ZONE 'Asia/Ho_Chi_Minh') * 10000000)::bigint + 621355968000000000)"

def normalized_sql(all_bays=False):
    branches = []
    for bay in BAYS:
        cols = [f"'{bay}'::text AS bay", '"UTCTimestamp_Ticks" AS ticks',
                'to_timestamp(("UTCTimestamp_Ticks" - 621355968000000000) / 10000000.0) AT TIME ZONE \'Asia/Ho_Chi_Minh\' AS ts_local']
        cols += [f'{measurement(bay, f)} AS {f}' for f in FIELDS]
        nonnull = ', '.join(measurement(bay, f) for f in FIELDS if measurement(bay, f) != 'NULL::real')
        branches.append('SELECT ' + ',\n       '.join(cols) + f'\nFROM public."Meas_{bay}"\n'
            + ("WHERE TRUE\n" if all_bays else "WHERE '" + bay + "' = {CommonRestriction_Bay}\n")
            + f'  AND "UTCTimestamp_Ticks" >= {ticks("From")}\n'
            + f'  AND "UTCTimestamp_Ticks" < {ticks("To")}\n'
            + f'  AND num_nonnulls({nonnull}) > 0')
    return '\nUNION ALL\n'.join(branches)

def source():
    root = ET.Element('MetaSource')
    add(root, 'GUID', guid('source')); add(root, 'Name', 'VPL MEAS')
    conn = add(add(root, 'Connections'), 'MetaConnection')
    add(conn, 'GUID', guid('connection')); add(conn, 'Name', 'VPL PostgreSQL (read only)')
    add(conn, 'DatabaseType', 'PostgreSQL'); add(conn, 'ConnectionType', 'PostgreSQL')
    add(conn, 'PostgreSQLConnectionString', 'Host=localhost;Port=55432;Database=MEAS;Username=vpl_reader;Application Name=ATDigital Report;Timeout=10;Command Timeout=60;Options=-c default_transaction_read_only=on;')
    add(root, 'ConnectionGUID', guid('connection'))
    add(root, 'Description', 'VPL MEAS read-only. Dev: set PGPASSFILE outside the repository. Desktop supplies credentials in memory. Timestamps and restrictions use Vietnam time.')
    metadata = add(root, 'MetaData')
    table = add(add(metadata, 'Tables'), 'MetaTable')
    add(table, 'GUID', guid('vpl_meas')); add(table, 'Name', 'vpl_meas'); add(table, 'Alias', 'vpl_meas')
    add(table, 'Sql', normalized_sql()); add(table, 'KeepColumnNames', 'true')
    columns = add(table, 'Columns')
    for name in ['bay', 'ticks', 'ts_local'] + FIELDS:
        col = add(columns, 'MetaColumn')
        add(col, 'GUID', guid('column/' + name)); add(col, 'Name', 'vpl_meas.' + name)
        add(col, 'Type', 'Text' if name == 'bay' else 'DateTime' if name == 'ts_local' else 'Numeric')
        add(col, 'DisplayName', name); add(col, 'Category', 'VPL')
    enums = add(metadata, 'Enums')
    for name, values in [('Bay', BAYS), ('Interval', ['1','2','5','10','15','20','30','60','120','180','360','720'])]:
        en = add(enums, 'MetaEnum'); add(en, 'GUID', guid('enum/' + name)); add(en, 'Name', name)
        evs = add(en, 'Values')
        for value in values:
            ev = add(evs, 'MetaEV'); add(ev, 'Id', value); add(ev, 'Val', value)
    save(root, ROOT / 'Repository/Sources/VPL MEAS.scfx')

TABLE_FIELDS = ['slot', 'uab', 'ubc', 'uca', 'ua', 'ub', 'uc', 'ia', 'ib', 'ic', 'i_n', 'f', 'p', 'q', 'pf', 'oil_temp', 'wind_temp', 'real_ts']
LABELS = ['Thời gian', 'U-Dây AB', 'U-Dây BC', 'U-Dây CA', 'U-Pha A', 'U-Pha B', 'U-Pha C', 'I PHASE A', 'I PHASE B', 'I PHASE C', 'I PHASE N', 'F', 'P', 'Q', 'PF', 'MBA Oil Temp', 'MBA Wind Temp', 'RealTS']

def sample_sql(chart=False):
    step = "make_interval(mins => CAST({CommonRestriction_Interval} AS integer))" if chart else "interval '30 minutes'"
    origin = 'CAST({CommonRestriction_From} AS timestamp)'
    data = normalized_sql()
    sql = f'WITH vpl_meas AS (\n{data}\n), first_samples AS (\n'
    sql += f'SELECT DISTINCT ON (slot) date_bin({step}, ts_local, {origin}) AS slot, ts_local AS real_ts, ' + ', '.join(FIELDS) + '\nFROM vpl_meas ORDER BY slot, ticks\n)\n'
    if chart:
        return sql + 'SELECT slot, ' + ', '.join(FIELDS) + ', real_ts FROM first_samples ORDER BY slot'
    return sql + 'SELECT slots.slot, ' + ', '.join('sample.' + f for f in TABLE_FIELDS[1:]) + '\n' + f'FROM generate_series({origin}, CAST({{CommonRestriction_To}} AS timestamp) - interval \'1 microsecond\', {step}) AS slots(slot)\nLEFT JOIN first_samples sample USING (slot) ORDER BY slots.slot'

def restrictions(model, chart=False, include_bay=True):
    rs = add(model, 'CommonRestrictions')
    for name, label, typ, value in ([('Bay', 'Ngăn lộ', 'Text', '132')] if include_bay else []) + [('From', 'Từ (giờ Việt Nam)', 'DateTime', 'ThisMonth'), ('To', 'Đến (không bao gồm)', 'DateTime', 'Now')] + ([('Interval', 'Tần suất (phút)', 'Numeric', '30')] if chart else []):
        r = add(rs, 'ReportRestriction'); add(r, 'GUID', guid(model.findtext('Name') + '/restriction/' + name))
        add(r, 'Name', name); add(r, 'DisplayName', label); add(r, 'TypeRe', typ)
        add(r, 'Prompt', 'PromptOneValue'); add(r, 'Operator', 'ValueOnly'); add(r, 'OperatorStyle', 'NotModifiable'); add(r, 'Required', 'true')
        if typ == 'DateTime':
            add(r, 'Date1Keyword', value)
        elif name in ['Bay', 'Interval']:
            add(r, 'EnumGUID', guid('enum/' + name)); add(add(r, 'EnumValues'), 'string', value)
        else:
            add(r, 'Value1', value)

def model(root, name, chart=False):
    m = add(root, 'ReportModel'); add(m, 'GUID', guid('model/' + name)); add(m, 'Name', name)
    add(m, 'SourceGUID', guid('report-source')); add(m, 'Alias', 'Master'); add(m, 'KeepColNames', 'true')
    add(m, 'UseRawSQL', 'true'); add(m, 'UseSelectDistinct', 'false'); add(m, 'CommandTimeout', '60')
    fields = ['slot'] + FIELDS if chart else TABLE_FIELDS
    elements = add(m, 'Elements')
    for i, f in enumerate(fields):
        typ = 'DateTime' if f in ['slot', 'real_ts'] else 'Numeric'
        e = add(elements, 'ReportElement'); add(e, 'GUID', guid(name + '/element/' + f)); add(e, 'Name', f)
        add(e, 'DisplayName', f if chart else LABELS[i]); add(e, 'Type', typ)
        add(e, 'PivotPosition', 'Data' if chart and f != 'slot' else 'Row')
        if f == 'slot' and chart: add(e, 'SerieDefinition', 'Axis')
        if chart and f != 'slot':
            add(e, 'EChartsSerie', 'Line')
            if f == 'f': add(e, 'YAxisType', 'Secondary')
        add(e, 'MetaColumnGUID', guid(name + '/column/' + f))
        add(e, 'DateTimeStandardFormat' if typ == 'DateTime' else 'NumericStandardFormat', 'Custom')
        add(e, 'Format', 'dd/MM/yyyy HH:mm:ss' if f == 'real_ts' else 'dd/MM/yyyy HH:mm' if f == 'slot' else ('N3' if f == 'pf' else 'N1' if f.startswith('i') else 'N2') if chart else '0.000' if f == 'pf' else '0.0' if f.startswith('i') else '0.00')
    t = add(m, 'Table'); add(t, 'GUID', guid(name + '/table')); add(t, 'Name', 'Master'); add(t, 'Alias', 'Master')
    add(t, 'Sql', sample_sql(chart)); add(t, 'KeepColumnNames', 'true')
    cols = add(t, 'Columns')
    for f in fields:
        c = add(cols, 'MetaColumn'); add(c, 'GUID', guid(name + '/column/' + f)); add(c, 'Name', f)
        add(c, 'Type', 'DateTime' if f in ['slot', 'real_ts'] else 'Numeric'); add(c, 'DisplayName', f)
    restrictions(m, chart)
    if not chart:
        add(m, 'FinalScript', '''@using Seal.Model
@using System.Linq
@{
    ReportModel model = Model;
    var bay = model.ExecutionCommonRestrictions.First(r => r.Name == "Bay").EnumValues.FirstOrDefault();
    foreach (var v in model.Report.AllViews.Where(v => v.TemplateName == "Data Table"))
        v.SetParameter(Parameter.ColumnsHiddenParameter, bay == "132" ? "" : "16;17");
}''')
    return m

def view(parent, key, template, name=None, model_name=None, params=None):
    v = add(parent, 'ReportView'); add(v, 'GUID', guid('view/' + key)); add(v, 'Name', name or template)
    add(v, 'TemplateName', template)
    if model_name: add(v, 'ModelGUID', guid('model/' + model_name))
    if params:
        ps = add(v, 'Parameters')
        for k, val in params.items():
            p = add(ps, 'Parameter'); add(p, 'Name', k); add(p, 'Value', val)
    add(v, 'SortOrder', len(list(parent)))
    return v

def raw_model(parent, name, sql, fields, include_bay=False):
    m = add(parent, 'ReportModel'); add(m, 'GUID', guid('model/' + name)); add(m, 'Name', name)
    add(m, 'SourceGUID', guid('report-source')); add(m, 'Alias', 'Master'); add(m, 'UseRawSQL', 'true'); add(m, 'KeepColNames', 'true')
    elements = add(m, 'Elements')
    t = add(m, 'Table'); add(t, 'GUID', guid(name + '/table')); add(t, 'Alias', 'Master'); add(t, 'Sql', sql); add(t, 'KeepColumnNames', 'true')
    cols = add(t, 'Columns')
    for f, typ in fields:
        c = add(cols, 'MetaColumn'); add(c, 'GUID', guid(name + '/column/' + f)); add(c, 'Name', f); add(c, 'Type', typ)
        e = add(elements, 'ReportElement'); add(e, 'GUID', guid(name + '/element/' + f)); add(e, 'Name', f); add(e, 'DisplayName', f); add(e, 'Type', typ); add(e, 'PivotPosition', 'Row'); add(e, 'MetaColumnGUID', guid(name + '/column/' + f))
    restrictions(m, include_bay=include_bay)
    return m

def annotations_sql():
    return '''SELECT "DateTimeUTCTicks" AS ticks,
to_timestamp(("DateTimeUTCTicks" - 621355968000000000) / 10000000.0) AT TIME ZONE 'Asia/Ho_Chi_Minh' AS ts_local,
COALESCE("Title", 'Sự kiện') AS title, COALESCE("Contents", '') AS contents
FROM public."Annotations"
WHERE "DateTimeUTCTicks" >= ''' + ticks('From') + '''
  AND "DateTimeUTCTicks" < ''' + ticks('To') + '''
  AND COALESCE("Hide", 0) = 0
  AND ("TagName" IS NULL OR "TagName" NOT ILIKE '%Bay%' OR position(lower('Bay' || {CommonRestriction_Bay}) in lower("TagName")) > 0)
ORDER BY "DateTimeUTCTicks"'''

def overview():
    sql = 'WITH data AS (\n' + normalized_sql(True) + '''
), latest AS (
SELECT DISTINCT ON (bay) bay,p,q,f,ts_local FROM data ORDER BY bay,ticks DESC
), stats AS (
SELECT bay, max(greatest(abs(ia),abs(ib),abs(ic),abs(i_n))) AS i_max,
count(DISTINCT date_bin(interval '30 minutes',ts_local,CAST({CommonRestriction_From} AS timestamp))) AS slots
FROM data GROUP BY bay
)
SELECT bays.bay, latest.p, latest.q, latest.f, stats.i_max, latest.ts_local AS updated_at,
round(100.0 * (1 - COALESCE(stats.slots,0)::numeric / greatest(1,ceil(extract(epoch FROM (CAST({CommonRestriction_To} AS timestamp)-CAST({CommonRestriction_From} AS timestamp)))/1800))), 1) AS missing_percent
FROM (VALUES ('132'),('402'),('432'),('472'),('474'),('TUC42')) bays(bay)
LEFT JOIN latest USING(bay) LEFT JOIN stats USING(bay) ORDER BY bays.bay'''
    root = ET.Element('Report'); add(root, 'GUID', guid('overview-report')); add(root, 'DisplayName', 'Tổng quan VPL'); add(root, 'ViewGUID', guid('view/overview-root'))
    s = add(add(root, 'Sources'), 'ReportSource'); add(s, 'GUID', guid('report-source')); add(s, 'Name', 'VPL MEAS (Repository)'); add(s, 'MetaSourceGUID', guid('source')); add(s, 'ConnectionGUID', '1')
    m = raw_model(add(root, 'Models'), 'Tổng quan', sql, [('bay','Text'),('p','Numeric'),('q','Numeric'),('f','Numeric'),('i_max','Numeric'),('updated_at','DateTime'),('missing_percent','Numeric')])
    m.find("CommonRestrictions/ReportRestriction[Name='From']/Date1Keyword").text = 'Today'
    rv = view(add(root, 'Views'), 'overview-root', 'Report', params={'show_guide':'False', 'serverpagination_enabled':'False'})
    mv = view(add(rv, 'Views'), 'overview-model', 'Model', model_name='Tổng quan', params={'show_charts':'False', 'show_data_tables':'False', 'show_summary_table':'False'})
    free = view(add(mv, 'Views'), 'overview-cards', 'Free')
    add(free, 'UseCustomTemplate', 'true')
    add(free, 'CustomTemplate', '''@using Seal.Model
@using System.Data
@using System.Globalization
@{
    Report report = Model;
    var model = report.CurrentView.ModelView.Model;
    string Display(DataRow row, string column, string format) {
        if (row.IsNull(column)) return "—";
        return ((IFormattable)row[column]).ToString(format, CultureInfo.GetCultureInfo("vi-VN"));
    }
}
<style>.vpl-kpis{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:18px;padding:16px}.vpl-kpi{display:block;text-decoration:none;color:#183650;background:white;border:1px solid #d7e2ed;border-radius:10px;padding:22px}.vpl-kpi:hover{border-color:#1685ab;box-shadow:0 4px 18px #d4e0ec}.vpl-kpi h2{font-size:24px;margin:0 0 20px}.vpl-kpi dl{display:grid;grid-template-columns:1fr 1fr;gap:9px}.vpl-kpi dd{text-align:right;margin:0}.vpl-kpi small{color:#526b80}@@media(max-width:800px){.vpl-kpis{grid-template-columns:repeat(2,minmax(0,1fr));}}</style>
<p style="padding:12px 18px">Tổng quan trong khoảng đã chọn. Bấm một thẻ để mở dashboard ngăn lộ. Ô “—” là thiếu số đo.</p>
<div class="vpl-kpis">
@foreach (DataRow row in model.ResultTable.Rows) {
    var bay = row["bay"].ToString();
    <a class="vpl-kpi" href="vpl://bay/@bay">
        <h2>Ngăn lộ @bay</h2>
        <dl><dt>P</dt><dd>@Display(row,"p","0.00")</dd><dt>Q</dt><dd>@Display(row,"q","0.00")</dd><dt>F (Hz)</dt><dd>@Display(row,"f","0.00")</dd><dt>I lớn nhất (A)</dt><dd>@Display(row,"i_max","0.0")</dd><dt>Mốc 30 phút thiếu</dt><dd>@Display(row,"missing_percent","0.0") %</dd></dl>
        <small>Cập nhật: @Display(row,"updated_at","dd/MM/yyyy HH:mm:ss")</small>
    </a>
}
</div>''')
    save(root, ROOT / 'Repository/Reports/VPL/00-Tong quan VPL.srex')

def report(charts=True):
    root = ET.Element('Report'); add(root, 'GUID', guid('report')); add(root, 'DisplayName', 'Vận hành ngăn lộ VPL')
    add(root, 'ViewGUID', guid('view/root'))
    s = add(add(root, 'Sources'), 'ReportSource'); add(s, 'GUID', guid('report-source')); add(s, 'Name', 'VPL MEAS (Repository)')
    add(s, 'MetaSourceGUID', guid('source')); add(s, 'ConnectionGUID', '1')
    models = add(root, 'Models'); model(models, 'Bảng 30 phút')
    if charts: model(models, 'Biểu đồ', True)
    raw_model(models, 'Sự kiện', annotations_sql(), [('ticks','Numeric'),('ts_local','DateTime'),('title','Text'),('contents','Text')], True)
    v = view(add(root, 'Views'), 'root', 'Report', params={'restriction_button':'True', 'show_guide':'False', 'culture':'vi-VN', 'serverpagination_enabled':'False', 'force_models_load':'True'})
    children = add(v, 'Views')
    if charts:
        mv = view(children, 'chart-model', 'Model', model_name='Biểu đồ', params={'show_data_tables':'False', 'show_summary_table':'False', 'show_page_tables':'False', 'nvd3_add_null_point':'False'})
        grid = view(add(mv, 'Views'), 'grid', 'Container Grid Flex', params={'container_css':'display:flex;flex-flow:row wrap;gap:12px;', 'items_css':'flex:1 1 28%;min-width:280px;\nflex:1 1 28%;min-width:280px;\nflex:1 1 28%;min-width:280px;\nwidth:100%;\nwidth:100%;'})
        plots = [('uln','U-LN (KV)','ua,ub,uc','A,B,C'), ('ull','U-LL (KV)','uab,ubc,uca','AB,BC,CA'), ('iphase','IPhase (A)','ia,ib,ic,i_n','A,B,C,N'), ('overview','Tổng quan','p,q,pf,f','P,Q,PF,F'), ('temperature','Nhiệt độ MBA (°C)','oil_temp,wind_temp','Oil,Wind')]
        grid_children = add(grid, 'Views')
        for key, title, names, labels in plots:
            view(grid_children, key, 'Chart Echarts', params={'echarts_title':title, 'echarts_title_position':'left', 'series_names':names, 'series_labels':labels, 'show_slider_zoom':'True', 'connect_nulls':'False', 'preserve_nulls':'True', 'show_empty_chart':'True', 'time_zone_offset':'420', 'annotations_model':'Sự kiện', 'echarts_show_toolbox':'True', 'echarts_height':'350px', 'echarts_colors':'["#23b5d3","#4c5377","#55c594","#ff8267"]', 'echarts_yaxis2_title':'Hz' if key == 'overview' else '', 'visible_when':'Bay=132' if key == 'temperature' else ''})
    mv = view(children, 'table-model', 'Model', model_name='Bảng 30 phút', params={'show_charts':'False', 'show_summary_table':'False', 'show_page_tables':'False'})
    view(add(mv, 'Views'), 'data-table', 'Data Table', params={'data_tables_fixheader':'True', 'data_tables_scrollx':'True', 'data_tables_scrolly':'480px', 'data_tables_pagination_enabled':'False', 'data_tables_responsive':'False', 'data_tables_sort_enabled':'False'})
    save(root, ROOT / 'Repository/Reports/VPL/Ngan lo.srex')

if __name__ == '__main__':
    source()
    report()
    overview()
