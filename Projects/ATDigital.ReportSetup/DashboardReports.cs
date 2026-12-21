using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Seal.Model;

internal static class DashboardReports
{
    public const string AssetsFile = "01-Tong quan tai san.srex";
    public const string TransformersFile = "02-May bien ap.srex";

    private const string AssetsCte = """
        WITH filtered_assets AS (
          SELECT ai.*, COALESCE(NULLIF(BTRIM(m.name), ''), 'Chưa khai báo') AS manufacturer_name,
                 m.id AS known_manufacturer_id
          FROM public.asset_info ai
          LEFT JOIN public.manufacturer m ON m.id = ai.manufacturer_id
          WHERE ({CommonValue_Manufacturer} = '' OR
                 COALESCE(NULLIF(BTRIM(m.name), ''), 'Chưa khai báo') ILIKE '%' || {CommonValue_Manufacturer} || '%')
            AND ({CommonValue_Year} = '' OR ai.manufacturing_year::text = {CommonValue_Year})
            AND ({CommonValue_Status} = '' OR COALESCE(ai.status::text, 'NULL') = {CommonValue_Status})
        )
        """;

    private const string TransformersCte = """
        WITH filtered_transformers AS (
          SELECT t.*, ai.asset_name, ai.serial_no, ai.manufacturing_year, ai.manufacturer_id,
                 COALESCE(NULLIF(BTRIM(m.name), ''), 'Chưa khai báo') AS manufacturer_name,
                 ai.updated_datetime AS asset_updated_at
          FROM public.transformer t
          LEFT JOIN public.asset_info ai ON ai.id = t.asset_info_id
          LEFT JOIN public.manufacturer m ON m.id = ai.manufacturer_id
          WHERE ({CommonValue_Manufacturer} = '' OR
                 COALESCE(NULLIF(BTRIM(m.name), ''), 'Chưa khai báo') ILIKE '%' || {CommonValue_Manufacturer} || '%')
            AND ({CommonValue_Year} = '' OR ai.manufacturing_year::text = {CommonValue_Year})
            AND ({CommonValue_Status} = '' OR COALESCE(t.status::text, 'NULL') = {CommonValue_Status})
        )
        """;

    private static readonly (string Table, string Label)[] Equipment = [
        ("transformer", "Máy biến áp"), ("current_transformer", "Máy biến dòng"),
        ("voltage_transformer", "Máy biến điện áp"), ("circuit_breaker", "Máy cắt"),
        ("disconnector", "Dao cách ly"), ("surge_arrester", "Chống sét van"),
        ("bushing", "Sứ xuyên"), ("power_cable", "Cáp điện")
    ];

    public static void Generate(Repository repository, MetaSource source)
    {
        string folder = Path.Combine(repository.ReportsFolder, "ATDigital");
        Directory.CreateDirectory(folder);
        BuildAssets(source).Save(Path.Combine(folder, AssetsFile));
        BuildTransformers(source).Save(Path.Combine(folder, TransformersFile));
        DataQualityReportBuilder.Generate(repository, source);
        Console.WriteLine(JsonSerializer.Serialize(new { Status = "PASS", Dashboards = 3, Folder = folder }));
    }

    private static Dashboard BuildAssets(MetaSource source)
    {
        var d = new Dashboard("assets", "Tổng quan tài sản", source,
            "Chỉ số, biểu đồ và bảng chéo đọc trực tiếp từ PostgreSQL, tổng hợp trên toàn bộ dữ liệu khớp bộ lọc.");
        var kpi = d.Model("kpis", "Các chỉ số tài sản", AssetsCte + """
            SELECT 'Phạm vi đang chọn' AS scope, COUNT(*)::bigint AS assets,
              (SELECT COUNT(*) FROM public.transformer t WHERE EXISTS
                 (SELECT 1 FROM filtered_assets a WHERE a.id=t.asset_info_id))::bigint AS transformers,
              COUNT(DISTINCT known_manufacturer_id)::bigint AS manufacturers,
              COALESCE(ROUND(100.0 * COUNT(*) FILTER (WHERE NULLIF(BTRIM(serial_no),'') IS NOT NULL)
                / NULLIF(COUNT(*),0), 1),0) AS serial_pct
            FROM filtered_assets
            """, Dim("scope", "Phạm vi"), Measure("assets", "Tổng tài sản"),
            Measure("transformers", "Máy biến áp"), Measure("manufacturers", "Nhà sản xuất"),
            Measure("serial_pct", "Có số serial", format: "0.0' %'"));
        d.Kpis(kpi);

        string equipment = string.Join("\nUNION ALL\n", Equipment.Select(e =>
            $"SELECT t.asset_info_id, '{e.Label}'::text AS equipment_type FROM public.\"{e.Table}\" t"));
        string equipmentCte = AssetsCte + ", equipment AS (" + equipment + ")\n";
        var groups = d.Model("equipment", "Số lượng theo loại thiết bị", equipmentCte + """
            SELECT e.equipment_type, COUNT(*)::bigint AS quantity
            FROM equipment e JOIN filtered_assets a ON a.id=e.asset_info_id
            GROUP BY e.equipment_type
            """, Axis("equipment_type", "Loại thiết bị"), Measure("quantity", "Số thiết bị", "Bar"));
        var makers = d.Model("manufacturers", "Top 10 nhà sản xuất", AssetsCte + """
            SELECT manufacturer_name, COUNT(*)::bigint AS quantity
            FROM filtered_assets GROUP BY manufacturer_name ORDER BY quantity DESC, manufacturer_name LIMIT 10
            """, Axis("manufacturer_name", "Nhà sản xuất"), Measure("quantity", "Số tài sản", "Bar"));
        var years = d.Model("years", "Phân bố năm sản xuất", AssetsCte + """
            SELECT CASE
              WHEN manufacturing_year IS NULL THEN 'Chưa khai báo'
              WHEN manufacturing_year < 1900 OR manufacturing_year > EXTRACT(YEAR FROM CURRENT_DATE)
                THEN 'Ngoài khoảng 1900–năm hiện tại'
              WHEN manufacturing_year < 1980 THEN '1900–1979'
              WHEN manufacturing_year < 1990 THEN '1980–1989'
              WHEN manufacturing_year < 2000 THEN '1990–1999'
              WHEN manufacturing_year < 2010 THEN '2000–2009'
              WHEN manufacturing_year < 2020 THEN '2010–2019'
              ELSE '2020–năm hiện tại' END AS year_group,
              COUNT(*)::bigint AS quantity
            FROM filtered_assets GROUP BY 1
            """, Axis("year_group", "Nhóm năm"), Measure("quantity", "Số tài sản", "Bar"));
        var serial = d.Model("serial", "Mức độ khai báo số serial", AssetsCte + """
            SELECT CASE WHEN NULLIF(BTRIM(serial_no),'') IS NULL THEN 'Chưa có serial' ELSE 'Đã có serial' END
              AS serial_group, COUNT(*)::bigint AS quantity FROM filtered_assets GROUP BY 1
            """, Axis("serial_group", "Serial"), Measure("quantity", "Số tài sản", "Pie"));
        d.Charts((groups, false, false), (makers, true, false), (years, true, false), (serial, false, true));

        var matrix = d.Model("matrix", "Nhà sản xuất × loại thiết bị", equipmentCte + """
            SELECT a.manufacturer_name, e.equipment_type, COUNT(*)::bigint AS quantity
            FROM equipment e JOIN filtered_assets a ON a.id=e.asset_info_id GROUP BY 1,2
            """, Dim("manufacturer_name", "Nhà sản xuất"),
            new Column("equipment_type", "Loại thiết bị", "Text", "Column"),
            Measure("quantity", "Số thiết bị", total: true));
        d.Table(matrix, "Bảng chéo: Nhà sản xuất × loại thiết bị",
            "Mỗi ô là số bản ghi thiết bị trong bảng phân loại tương ứng, theo bộ lọc đang chọn.");
        var details = d.Model("details", "Tài sản cập nhật gần nhất", AssetsCte + """
            SELECT id::text AS asset_id, asset_name, serial_no, manufacturer_name,
              manufacturing_year::text AS manufacturing_year, operational_status, status::text AS db_status,
              TO_CHAR(updated_datetime,'YYYY-MM-DD HH24:MI:SS') AS updated_at
            FROM filtered_assets ORDER BY updated_datetime DESC NULLS LAST, id DESC LIMIT 100
            """, Dim("asset_id", "Mã tài sản"), Dim("asset_name", "Tên tài sản"), Dim("serial_no", "Số serial"),
            Dim("manufacturer_name", "Nhà sản xuất"), Dim("manufacturing_year", "Năm sản xuất"),
            Dim("operational_status", "Trạng thái vận hành"), Dim("db_status", "Status DB"), Dim("updated_at", "Cập nhật"));
        d.Table(details, "100 tài sản cập nhật gần nhất", "Danh sách chi tiết của bộ lọc đang chọn.");
        return d;
    }

    private static Dashboard BuildTransformers(MetaSource source)
    {
        var d = new Dashboard("transformers", "Đội máy biến áp", source,
            "Thống kê máy biến áp theo nhà sản xuất, số pha và tổ đấu dây; bộ lọc trạng thái áp dụng cho bảng transformer.");
        var kpi = d.Model("kpis", "Các chỉ số máy biến áp", TransformersCte + """
            SELECT 'Phạm vi đang chọn' AS scope, COUNT(*)::bigint AS transformers,
              COUNT(*) FILTER (WHERE phases='THREE')::bigint AS three_phase,
              COUNT(*) FILTER (WHERE phases='ONE')::bigint AS one_phase,
              COALESCE(ROUND(100.0 * COUNT(*) FILTER (WHERE NULLIF(BTRIM(vector_group),'') IS NOT NULL)
                / NULLIF(COUNT(*),0),1),0) AS vector_pct
            FROM filtered_transformers
            """, Dim("scope", "Phạm vi"), Measure("transformers", "Tổng máy biến áp"),
            Measure("three_phase", "Ba pha"), Measure("one_phase", "Một pha"),
            Measure("vector_pct", "Có khai báo tổ đấu dây", format: "0.0' %'"));
        d.Kpis(kpi);
        const string phase = "CASE WHEN phases='THREE' THEN 'Ba pha' WHEN phases='ONE' THEN 'Một pha' ELSE COALESCE(NULLIF(BTRIM(phases),''),'Chưa khai báo') END";
        var phases = d.Model("phases", "Cơ cấu số pha", TransformersCte +
            $"SELECT {phase} AS phase_group, COUNT(*)::bigint AS quantity FROM filtered_transformers GROUP BY 1",
            Axis("phase_group", "Số pha"), Measure("quantity", "Số máy", "Pie"));
        var makers = d.Model("manufacturers", "Top 10 nhà sản xuất máy biến áp", TransformersCte + """
            SELECT manufacturer_name, COUNT(*)::bigint AS quantity FROM filtered_transformers
            GROUP BY manufacturer_name ORDER BY quantity DESC, manufacturer_name LIMIT 10
            """, Axis("manufacturer_name", "Nhà sản xuất"), Measure("quantity", "Số máy", "Bar"));
        var vectors = d.Model("vectors", "Top 10 tổ đấu dây đã khai báo", TransformersCte + """
            SELECT vector_group, COUNT(*)::bigint AS quantity FROM filtered_transformers
            WHERE NULLIF(BTRIM(vector_group),'') IS NOT NULL
            GROUP BY vector_group ORDER BY quantity DESC, vector_group LIMIT 10
            """, Axis("vector_group", "Tổ đấu dây"), Measure("quantity", "Số máy", "Bar"));
        var quality = d.Model("completeness", "Mức độ khai báo thông tin máy biến áp", TransformersCte + """
            SELECT 'Số serial'::text AS field_name, COUNT(*) FILTER(WHERE NULLIF(BTRIM(serial_no),'') IS NOT NULL)::bigint AS declared,
              COUNT(*) FILTER(WHERE NULLIF(BTRIM(serial_no),'') IS NULL)::bigint AS missing FROM filtered_transformers
            UNION ALL SELECT 'Năm sản xuất',COUNT(manufacturing_year)::bigint,COUNT(*) FILTER(WHERE manufacturing_year IS NULL)::bigint FROM filtered_transformers
            UNION ALL SELECT 'Tổ đấu dây',COUNT(*) FILTER(WHERE NULLIF(BTRIM(vector_group),'') IS NOT NULL)::bigint,
              COUNT(*) FILTER(WHERE NULLIF(BTRIM(vector_group),'') IS NULL)::bigint FROM filtered_transformers
            UNION ALL SELECT 'Tần số định mức',COUNT(rated_frequency)::bigint,COUNT(*) FILTER(WHERE rated_frequency IS NULL)::bigint FROM filtered_transformers
            """, Axis("field_name", "Trường thông tin"), Measure("declared", "Đã khai báo", "Bar"),
            Measure("missing", "Chưa khai báo", "Bar"));
        d.Charts((phases, false, true), (makers, true, false), (vectors, true, false), (quality, true, false));
        var matrix = d.Model("matrix", "Nhà sản xuất × số pha", TransformersCte +
            $"SELECT manufacturer_name, {phase} AS phase_group, COUNT(*)::bigint AS quantity FROM filtered_transformers GROUP BY 1,2",
            Dim("manufacturer_name", "Nhà sản xuất"), new Column("phase_group", "Số pha", "Text", "Column"),
            Measure("quantity", "Số máy", total: true));
        d.Table(matrix, "Bảng chéo: Nhà sản xuất × số pha", "Tổng hợp trên toàn bộ máy biến áp khớp bộ lọc.");
        const string listTitle = "Danh sách máy biến áp";
        var details = d.Model("details", listTitle, TransformersCte + TransformerDetailsSql,
            Dim("transformer_id", "Mã máy"), Dim("asset_name", "Tên tài sản"), Dim("manufacturer_name", "Nhà sản xuất"),
            Dim("serial_no", "Số serial"), Dim("manufacturing_year", "Năm sản xuất"), Dim("phases", "Số pha"),
            Dim("ratio", "Ratio"), Dim("vector_group", "Tổ đấu dây"), Dim("tap_configuration", "Tap Configuration"),
            Dim("uk", "Uk%"), Dim("frequency", "Tần số"), Dim("db_status", "Status DB"));
        d.TransformerFilters(details);
        d.Table(details, listTitle, "", transformerList: true);
        return d;
    }

    private const string TransformerDetailsSql = """
        , rated_voltages AS (
          SELECT DISTINCT ON (vr.transformer_id, UPPER(vr.winding))
            vr.transformer_id, UPPER(vr.winding) AS winding,
            CASE WHEN UPPER(vr.voltage_l_l_unit) = 'V' THEN vr.voltage_l_l / 1000.0 ELSE vr.voltage_l_l END AS kv
          FROM public.voltage_rating vr
          JOIN filtered_transformers t ON t.id = vr.transformer_id
          WHERE UPPER(vr.winding) IN ('PRIM', 'SEC', 'TERT')
            AND vr.voltage_l_l::text NOT IN ('NaN', 'Infinity', '-Infinity')
          ORDER BY vr.transformer_id, UPPER(vr.winding), vr.id DESC
        ), voltage_ratios AS (
          SELECT transformer_id, STRING_AGG(TRIM_SCALE(kv::text::numeric)::text, ' / ' ORDER BY
            CASE winding WHEN 'PRIM' THEN 1 WHEN 'SEC' THEN 2 ELSE 3 END) || ' kV' AS ratio,
            BOOL_OR(winding = 'TERT') AS has_tertiary
          FROM rated_voltages GROUP BY transformer_id
        ), impedances AS (
          SELECT sci.transformer_id, ARRAY_AGG(DISTINCT sci.impedance::text) AS uk_values
          FROM public.short_circuit_impedance sci
          JOIN filtered_transformers t ON t.id = sci.transformer_id
          WHERE sci.impedance::text NOT IN ('NaN', 'Infinity', '-Infinity')
          GROUP BY sci.transformer_id
        ), tap_types AS (
          SELECT tc.transformer_id,
            STRING_AGG(NULLIF(BTRIM(tc.type), ''), ', ' ORDER BY LOWER(BTRIM(tc.type)), tc.id) AS types
          FROM public.tap_changer tc
          JOIN filtered_transformers t ON t.id = tc.transformer_id
          GROUP BY tc.transformer_id
        ), tap_counts AS (
          SELECT tc.transformer_id, COUNT(DISTINCT tv.voltage) AS voltage_count
          FROM public.tap_changer tc
          JOIN filtered_transformers t ON t.id = tc.transformer_id
          JOIN public.tap_changer_voltage tv ON tv.tap_changer_id = tc.id AND tv.voltage IS NOT NULL
          GROUP BY tc.transformer_id
        )
        SELECT t.id::text AS transformer_id, t.asset_name, t.manufacturer_name, t.serial_no,
          t.manufacturing_year::text AS manufacturing_year, t.phases, t.vector_group,
          t.vector_group_prim, t.vector_group_sec, t.vector_group_sec_val,
          t.vector_group_tertiary, t.vector_group_tertiary_val,
          COALESCE(v.has_tertiary, FALSE)
            OR UPPER(COALESCE(t.asset_type, '')) IN ('THREE_WINDING', 'AUTO_WITH_TERT') AS has_tertiary,
          v.ratio, CASE WHEN p.types IS NOT NULL OR c.voltage_count IS NOT NULL
            THEN CONCAT_WS(' ', p.types, COALESCE(c.voltage_count, 0), 'taps') END AS tap_configuration,
          i.uk_values, NULL::text AS uk, CONCAT_WS(' ',t.rated_frequency::text,t.rated_frequency_unit) AS frequency,
          t.status::text AS db_status
        FROM filtered_transformers t
        LEFT JOIN voltage_ratios v ON v.transformer_id = t.id
        LEFT JOIN impedances i ON i.transformer_id = t.id
        LEFT JOIN tap_types p ON p.transformer_id = t.id
        LEFT JOIN tap_counts c ON c.transformer_id = t.id
        ORDER BY CASE WHEN BTRIM(t.serial_no) NOT ILIKE '%unknown%' THEN LOWER(NULLIF(BTRIM(t.serial_no), '')) END
          NULLS LAST, t.id
        """;

    private static Column Dim(string name, string label) => new(name, label, "Text", "Row");
    private static Column Axis(string name, string label) => new(name, label, "Text", "Row", Axis: true);
    private static Column Measure(string name, string label, string chart = "None", string? format = null, bool total = false)
        => new(name, label, "Numeric", "Data", chart, Format: format, Total: total);
    private sealed record Column(string Name, string Label, string Type, string Pivot, string Chart = "None",
        bool Axis = false, string? Format = null, bool Total = false);

    private sealed class Dashboard(string key, string title, MetaSource source, string subtitle)
    {
        private readonly List<XElement> _models = [];
        private readonly List<XElement> _views = [];

        public XElement Model(string modelKey, string name, string sql, params Column[] columns)
        {
            string prefix = key + ":" + modelKey;
            var elements = new XElement("Elements");
            var metadata = new XElement("Columns");
            foreach (var c in columns)
            {
                elements.Add(new XElement("ReportElement", E("GUID", Id(prefix + ":el:" + c.Name)),
                    E("Name", c.Name), E("DisplayName", c.Label), E("Type", c.Type), E("PivotPosition", c.Pivot),
                    E("AggregateFunction", "Sum"), E("NumericStandardFormat", c.Format is null ? "Numeric0" : "Custom"),
                    c.Format is null ? null : E("Format", c.Format), E("EChartsSerie", c.Chart),
                    E("SerieDefinition", c.Axis ? "Axis" : "None"), E("ShowTotal", c.Total ? "RowColumn" : "No"),
                    E("MetaColumnGUID", Id(prefix + ":col:" + c.Name))));
                metadata.Add(new XElement("MetaColumn", E("GUID", Id(prefix + ":col:" + c.Name)), E("Name", c.Name),
                    E("Type", c.Type), E("DisplayName", c.Label), E("Category", name)));
            }
            var model = new XElement("ReportModel", E("GUID", Id(prefix + ":model")), E("Name", name),
                E("SourceGUID", Id(key + ":source")), E("Alias", "Master"), E("KeepColNames", "true"),
                E("UseRawSQL", "true"), E("UseSelectDistinct", "false"), E("CommandTimeout", "60"), elements,
                new XElement("Table", E("GUID", Id(prefix + ":table")), E("Sql", sql), E("Alias", "Master"),
                    E("DynamicColumns", "true"), E("KeepColumnNames", "true"), metadata),
                new XElement("CommonRestrictions", Filter("Manufacturer", "Nhà sản xuất (chứa)"),
                    Filter("Year", "Năm sản xuất (trống = tất cả)"), Filter("Status", "Status DB (0 / 2 / NULL; trống = tất cả)")));
            _models.Add(model);
            return model;
        }

        public void Kpis(XElement model)
        {
            var kpi = View("kpi", "KPI", "Chỉ số tổng quan", P(("kpi_class", "atd-kpis"),
                ("kpi_trend_index", "0"), ("kpi_trend_color", "btn-light"), ("kpi_trend_icon", "none"),
                ("kpi_css", "display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:14px;"),
                ("kpi_button_css", "display:flex;flex-direction:column;align-items:flex-start;gap:8px;padding:20px;white-space:normal;text-align:left;cursor:default;")));
            _views.Add(ModelView(model, kpi, "margin:0 0 18px;padding:0;"));
        }

        public void Charts(params (XElement Model, bool Horizontal, bool Pie)[] charts)
        {
            var grid = View("charts-grid", "Container Grid Flex", "Biểu đồ phân tích",
                P(("container_css", "display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,380px),1fr));gap:18px;margin-bottom:18px;"),
                  ("default_item_css", "min-width:0;")));
            var children = new XElement("Views");
            foreach (var (model, horizontal, pie) in charts)
            {
                string modelId = model.Element("GUID")!.Value;
                var chart = View(modelId + ":chart", "Chart Echarts", model.Element("Name")!.Value,
                    P(("echarts_height", "360px"), ("echarts_show_legend", pie || model.Element("Elements")!.Elements().Count(c => c.Element("PivotPosition")?.Value == "Data") > 1 ? "True" : "False"),
                      ("echarts_bar_horizontal", horizontal ? "True" : "False"), ("echarts_show_datalabels", pie ? "False" : "True"),
                      ("echarts_pie_radius", "48%,70%"), ("echarts_colors", "['#235da5','#22a699','#f3ac48','#8397b3','#866bc6','#dc7481','#55b4d4','#78974f']")));
                var mv = ModelView(model, chart, PanelStyle);
                mv.Element("Parameters")!.Add(new XElement("Parameter", E("Name", "model_summary"),
                    E("Value", "<h3 class=\"atd-section-title\">" + model.Element("Name")!.Value + "</h3>")));
                children.Add(mv);
            }
            grid.Add(children);
            _views.Add(grid);
        }

        public void TransformerFilters(XElement model)
        {
            var restriction = Filter("TransformerTechnicalFilters", "Bộ lọc kỹ thuật");
            string restrictionId = restriction.Element("GUID")!.Value;
            restriction.Add(E("MetaColumnGUID", model.Element("Elements")!.Elements()
                .Single(e => e.Element("Name")!.Value == "transformer_id").Element("MetaColumnGUID")!.Value));
            // Keep this restriction in the Seal model. In raw SQL mode the load script applies its values.
            model.Add(E("Restriction", "[" + restrictionId + "]"), new XElement("Restrictions", restriction),
                E("LoadScript", "@{ Seal.Helpers.ATDigitalTransformerFilters.Apply((Seal.Model.ReportModel)Model); }"));

            _views.Add(View("technical-filters", "Restrictions", "Bộ lọc kỹ thuật",
                new XElement("RestrictionsGUID", E("string", restrictionId)),
                E("UseCustomTemplate", "true"),
                E("CustomTemplate", """
                    @using Seal.Model
                    @{ ReportView view = ((Report)Model).CurrentView; }
                    @Include(view.GetPartialTemplateKey("Restrictions.iTransformerFilters", view), view)
                    """)));
        }

        public void Table(XElement model, string heading, string description, bool transformerList = false)
        {
            var table = View(model.Element("GUID")!.Value + ":table-view", "Data Table", heading,
                transformerList
                    ? P(("data_tables_pagination_size", "10"), ("data_tables_sort_configuration", ""),
                        ("data_tables_responsive", "False"), ("data_tables_scrollx", "True"))
                    : P(("data_tables_pagination_size", "10")));
            var mv = ModelView(model, table, PanelStyle + "margin-bottom:18px;");
            mv.Element("Parameters")!.Add(new XElement("Parameter", E("Name", "model_summary"),
                E("Value", "<h3 class=\"atd-section-title\">" + heading + "</h3>" +
                    (description.Length == 0 ? "" : "<p class=\"atd-note\">" + description + "</p>"))));
            if (transformerList) mv.Element("Parameters")!.Add(P(("force_execution", "True")).Elements());
            _views.Add(mv);
        }

        public void Save(string path)
        {
            var rootView = View("root", "Report", title, P(("container_fluid", "True"),
                ("report_summary", Hero()), ("report_description", subtitle), ("additional_css", Styles),
                ("force_execution", "True"), ("restrictions_per_row", "3"),
                ("restriction_button", "False"),
                ("information_mode", "enabled"), ("messages_mode", "enabled"),
                ("restrictions_footer", "<p class=\"atd-note\">Để trống để xem tất cả. Status DB giữ nguyên giá trị gốc; bấm Execute để áp dụng bộ lọc.</p>")));
            rootView.Add(new XElement("Views", _views));
            var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("Report",
                E("GUID", Id(key + ":report")), E("DisplayName", title), E("ViewGUID", rootView.Element("GUID")!.Value),
                new XElement("Sources", new XElement("ReportSource", E("GUID", Id(key + ":source")),
                    E("Name", "ATDigital Report (Repository)"), E("ConnectionGUID", source.ConnectionGUID), E("MetaSourceGUID", source.GUID))),
                new XElement("Models", _models), new XElement("Views", rootView), E("Cancel", "false")));
            doc.Save(path);
        }

        private XElement Filter(string name, string label) => new("ReportRestriction", E("GUID", Id(key + ":filter:" + name)),
            E("Name", name), E("DisplayName", label), E("Type", "Text"), E("TypeEd", "Text"), E("TypeRe", "Text"),
            E("Prompt", "PromptOneValue"), E("Operator", "ValueOnly"), E("OperatorStyle", "NotModifiable"), E("Value1", ""));
        private XElement ModelView(XElement model, XElement child, string style) =>
            View(model.Element("GUID")!.Value + ":model-view", "Model", model.Element("Name")!.Value,
                P(("model_class", "atd-panel"), ("model_css", style), ("show_summary_table", "False"), ("show_page_tables", "False")),
                new XElement("Views", child), E("ModelGUID", model.Element("GUID")!.Value));
        private XElement View(string viewKey, string template, string name, params object[] contents) =>
            new("ReportView", E("GUID", Id(key + ":view:" + viewKey)), E("Name", name), E("TemplateName", template), contents,
                E("SortOrder", (_views.Count + 1).ToString()));
        private string Hero() => "<section class=\"atd-hero\"><div class=\"atd-eyebrow\">ATDIGITAL · BÁO CÁO PHÂN TÍCH</div>" +
            "<h1>" + title + "</h1><p>" + subtitle + "</p><div class=\"atd-links\">" +
            Link(AssetsFile, "Tổng quan tài sản") + Link(TransformersFile, "Máy biến áp") + Link(DataQualityReportBuilder.FileName, "Data Quality") +
            Link("00-Tong quan du lieu.srex", "Danh mục 120 bảng") + "</div></section>";
    }

    private const string PanelStyle = "padding:18px 12px;background:white;border:1px solid #e2e8f0;border-radius:14px;min-width:0;box-shadow:0 3px 12px #12284608;";
    private const string Styles = """
        .atd-hero{padding:24px;margin:8px 0 18px;border-radius:16px;background:linear-gradient(115deg,#0c376b,#235da5);color:white}
        .atd-eyebrow{font-size:11px;letter-spacing:1.6px;opacity:.8}.atd-hero h1{font-size:28px;font-weight:700;margin:9px 0}
        .atd-hero p{font-size:14px;line-height:1.6;max-width:900px;opacity:.9}.atd-links{display:flex;gap:9px;flex-wrap:wrap;margin-top:16px}
        .atd-links a{color:white!important;text-decoration:none;padding:7px 13px;border:1px solid #ffffff60;border-radius:8px;font-size:13px}
        .atd-links a:hover{background:#ffffff20}.atd-kpis .btn{border:1px solid #e2e8f0;border-top:4px solid #235da5;border-radius:12px;background:white;color:#52637a;font-size:13px}
        .atd-kpis .btn strong{display:block;color:#173d6e;font-size:32px;line-height:1.15}.atd-kpis .btn:nth-child(2){border-top-color:#22a699}
        .atd-kpis .btn:nth-child(3){border-top-color:#f3ac48}.atd-kpis .btn:nth-child(4){border-top-color:#866bc6}
        .atd-kpis .btn>span{display:none}
        .atd-section-title{font-size:17px;font-weight:650;color:#173d6e;margin:0 0 14px}.atd-note{font-size:12px;color:#65758a;margin:5px 0 14px}
        .atd-panel .container-fluid{padding-left:8px;padding-right:8px}.atd-panel .dataTable{font-size:12px}
        @media(max-width:900px){.atd-kpis{grid-template-columns:repeat(2,minmax(0,1fr))!important}}
        @media(max-width:600px){.atd-hero{padding:18px}.atd-hero h1{font-size:23px}.atd-kpis .btn strong{font-size:27px}}
        @media(max-width:380px){.atd-kpis{grid-template-columns:1fr!important}}
        """;
    private static string Link(string filename, string label) => "<a href=\"SWExecuteReport?path=" +
        Uri.EscapeDataString("/ATDigital/" + filename) + "\" target=\"_blank\" rel=\"noopener\">" + label + "</a>";
    private static XElement E(string name, string value) => new(name, value);
    private static XElement P(params (string Name, string Value)[] values) => new("Parameters",
        values.Select(v => new XElement("Parameter", E("Name", v.Name), E("Value", v.Value))));
    private static string Id(string key) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("ATDigital Dashboards:" + key))[..16]).ToString();
}
