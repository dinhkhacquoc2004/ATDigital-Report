using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Seal.Helpers;
using Seal.Model;

internal static class DataQualityReportBuilder
{
    public const string FileName = "03-Data Quality.srex";
    private static readonly string[] Names = ["orgId", "voltageLevel", "manufacturerId", "assetClass", "status"];
    private static readonly string[] Labels = ["Organisation", "Voltage level", "Manufacturer", "Asset class", "Status"];
    private static readonly string[] Options = ["organisations", "voltageLevels", "manufacturers", "assetClasses", "statuses"];
    private static readonly string[] Classes = ["Transformer", "Circuit Breaker", "Current Transformer (CT)", "Voltage Transformer (VT)", "Disconnector", "Surge Arrester", "Bushing"];
    private sealed record Column(string Name, string Label, bool Numeric = false, string Pivot = "Row", string Chart = "None", bool Axis = false, string? Format = null, bool Html = false, bool Total = false);

    public static void Generate(Repository repository, MetaSource source)
    {
        var models = new List<XElement>();
        var views = new List<XElement>();
        var choices = ATDigitalDataQualityHelper.GetOptions(repository);
        var enums = new XElement("Enums");
        for (int i = 0; i < Names.Length; i++)
        {
            var values = new XElement("Values", new XElement("MetaEV", E("Id", ""), E("Val", "All")));
            foreach (var option in choices.GetProperty(Options[i]).EnumerateArray())
                values.Add(new XElement("MetaEV", E("Id", option.GetProperty("value").ToString()),
                    E("Val", option.GetProperty("label").GetString() + " (" + option.GetProperty("count").GetDouble().ToString("N0") + ")")));
            enums.Add(new XElement("MetaEnum", E("GUID", Id("enum:" + Names[i])), E("Name", "DQ_" + Names[i]), E("UsePosition", "true"), values));
        }
        var cards = new (string Key, string Label, bool Pct, string Color)[] {
            ("overallCompletenessPct", "Overall completeness", true, "range"),
            ("assetsWithMissingFields", "Assets with missing fields", false, "btn-danger"),
            ("missingNameplates", "Missing nameplates", false, "btn-warning"),
            ("phaseMonitoredAssets", "Phase-monitored assets", false, "btn-primary"),
            ("balancedGroupsPct", "Balanced groups", true, "range"),
            ("phaseMismatches", "Phase mismatches", false, "btn-danger")
        };
        var cardViews = new XElement("Views");
        foreach (var card in cards)
        {
            var model = Model("card:" + card.Key, card.Label,
                new("scope", "Scope"), new("value", card.Label, true, "Data", Format: card.Pct ? "0.0'%'" : null));
            var kpi = View("kpi:" + card.Key, "KPI", card.Label, P(("kpi_class", "dq-kpi"), ("kpi_trend_index", "0"),
                ("kpi_trend_color_useval", card.Pct ? "True" : "False"),
                ("kpi_trend_color", card.Color == "range" ? "btn-danger|50\nbtn-warning|80\nbtn-success" : card.Color),
                ("kpi_trend_icon", "none"), ("kpi_button_css", "width:100%;display:flex;flex-direction:column;align-items:flex-start;gap:12px;text-align:left;white-space:normal;padding:20px;cursor:default;")));
            cardViews.Add(ModelView(model, kpi, "margin:0;padding:0;"));
        }
        views.Add(View("cards", "Container Grid Flex", "Quality indicators", P(("container_class", "dq-card-grid"),
            ("container_css", "display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:14px;margin-bottom:18px;"),
            ("default_item_css", "min-width:0;")), cardViews));

        var categoryModel = Model("categories", "Completeness by category", new("category", "Category", Axis: true),
            new("completeness", "% complete", true, "Data", "Bar", Format: "0.0'%'"));
        var categoryView = View("categories-chart", "Chart Echarts", "Completeness by category",
            E("CustomTemplate", CategoryChart));
        var statusModel = Model("statuses", "Quality status distribution", new("status", "Status", Axis: true),
            new("assets", "Assets", true, "Data", "Pie"));
        var statusView = View("status-chart", "Chart Echarts", "Quality status distribution", E("CustomTemplate", StatusChart));
        views.Add(View("charts", "Container Grid Flex", "Quality charts", P(("container_css", "display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,390px),1fr));gap:18px;margin-bottom:18px;"),
            ("default_item_css", "min-width:0;")), new XElement("Views",
                Panel(categoryModel, categoryView, "Completeness by category"), Panel(statusModel, statusView, "Quality status distribution"))));

        var phases = Model("phases", "Asset count by phase", new("asset_class", "Asset class"),
            new("phase_a", "Phase A", true, Total: true), new("phase_b", "Phase B", true, Total: true),
            new("phase_c", "Phase C", true, Total: true), new("quality_status", "Status", Html: true));
        views.Add(Panel(phases, Table("phases", false), "Asset count by phase — A / B / C"));

        var pages = new XElement("Views");
        foreach (var type in Classes)
        {
            var model = Model("missing:" + type, "Missing fields — " + type, new("field", "Field"), new("category", "Category"),
                new("missing_count", "Missing / Total"), new("missing_pct", "Missing %", true, Format: "0.0'%'"));
            pages.Add(View("tab:" + type, "Tab Page", type, new XElement("Views", ModelView(model, Table(type, false), "padding:12px 0;"))));
        }
        views.Add(View("missing-heading", "Free", "Missing key fields", E("CustomTemplate", "<h3 class=\"dq-section-title\">Missing key fields</h3><p>Each asset-type tab includes the common key fields plus its asset-specific key fields.</p>")));
        views.Add(View("missing-tabs", "Container Grid Flex", "Missing key fields", P(("container_css", PanelCss)),
            new XElement("Views", View("field-tabs", "Tab Control", "Missing key fields", P(("tab_style", "pill")), pages))));

        var root = View("root", "Report", "Asset Data Quality", P(("container_fluid", "True"),
            ("report_summary", "<section class=\"dq-hero\"><h1>Asset Data Quality</h1><p>Completeness, key-field coverage and phase-balance monitoring · Live data</p><div class=\"dq-links\">" + Link(DashboardReports.AssetsFile, "Asset Overview") + Link(DashboardReports.TransformersFile, "Transformer Fleet") + Link(FileName, "Data Quality") + "</div></section>"),
            ("report_description", "Live Data Quality measurements calculated directly from PostgreSQL, with native Seal charts and filters."),
            ("force_execution", "True"), ("restriction_button", "True"), ("restrictions_per_row", "5"),
            ("information_mode", "enabled"), ("messages_mode", "enabled"), ("additional_css", Styles), ("additional_js", ResetScript)),
            new XElement("Views", views));
        var reportSource = new XElement("ReportSource", E("GUID", Id("source")), E("Name", "ATDigital Report (Repository)"),
            E("ConnectionGUID", source.ConnectionGUID), E("MetaData", ""), E("MetaSourceGUID", source.GUID));
        reportSource.Element("MetaData")!.Add(enums);
        var report = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("Report", E("GUID", Id("report")),
            E("DisplayName", "Asset Data Quality"), E("InitScript", "@{ Seal.Helpers.ATDigitalDataQualityHelper.Reset((Seal.Model.Report)Model); }"),
            E("ViewGUID", root.Element("GUID")!.Value), new XElement("Sources", reportSource), new XElement("Models", models),
            new XElement("Views", root), E("Cancel", "false")));
        foreach (var list in report.Descendants("Views"))
        {
            int order = 1;
            foreach (var item in list.Elements("ReportView")) item.Element("SortOrder")!.Value = (order++).ToString();
        }
        foreach (var item in report.Descendants("ReportView").Where(v => v.Element("CustomTemplate") != null))
            item.Add(E("UseCustomTemplate", "true"));
        report.Save(Path.Combine(repository.ReportsFolder, "ATDigital", FileName));

        XElement Model(string section, string name, params Column[] columns)
        {
            var elements = new XElement("Elements"); var metadata = new XElement("Columns");
            foreach (var c in columns)
            {
                elements.Add(new XElement("ReportElement", E("GUID", Id(section + ":element:" + c.Name)), E("Name", c.Name), E("DisplayName", c.Label),
                    E("Type", c.Numeric ? "Numeric" : "Text"), E("PivotPosition", c.Pivot), E("AggregateFunction", "Sum"),
                    E("NumericStandardFormat", c.Format == null ? "Numeric0" : "Custom"), c.Format == null ? null : E("Format", c.Format),
                    E("EChartsSerie", c.Chart), E("SerieDefinition", c.Axis ? "Axis" : "None"), E("ContainsHtml", c.Html ? "true" : "false"),
                    E("ShowTotal", c.Total ? "Column" : "No"), E("MetaColumnGUID", Id(section + ":column:" + c.Name))));
                metadata.Add(new XElement("MetaColumn", E("GUID", Id(section + ":column:" + c.Name)), E("Name", c.Name), E("DisplayName", c.Label), E("Type", c.Numeric ? "Numeric" : "Text")));
            }
            string sql = "SELECT " + string.Join(", ", columns.Select(c => "NULL::" + (c.Numeric ? "double precision" : "text") + " AS \"" + c.Name + "\"")) +
                ", " + string.Join(", ", Names.Select(n => "{CommonValue_" + n + "}::text AS \"_filter_" + n + "\"")) + " WHERE FALSE";
            var model = new XElement("ReportModel", E("GUID", Id(section + ":model")), E("Name", name), E("SourceGUID", Id("source")),
                E("Alias", "Master"), E("UseRawSQL", "true"), E("KeepColNames", "true"), E("ShareResultTable", "false"),
                E("LoadScript", "@{ Seal.Helpers.ATDigitalDataQualityHelper.LoadModel((Seal.Model.ReportModel)Model, " + System.Text.Json.JsonSerializer.Serialize(section) + "); }"),
                elements, new XElement("Table", E("GUID", Id(section + ":table")), E("Sql", sql), E("Alias", "Master"), E("DynamicColumns", "true"), metadata),
                new XElement("CommonRestrictions", Names.Select((n, i) => new XElement("ReportRestriction", E("GUID", Id("restriction:" + n)), E("Name", n),
                    E("DisplayName", Labels[i]), E("Type", "Text"), E("TypeEd", "Text"), E("TypeRe", "Text"), E("EnumGUIDEL", Id("enum:" + n)),
                    E("Prompt", "PromptOneValue"), E("Operator", "ValueOnly"), E("OperatorStyle", "NotModifiable"), E("TriggerExecution", "true"),
                    E("DisplayOrderRE", i.ToString()), new XElement("EnumValues", new XElement("string", ""))))));
            models.Add(model); return model;
        }
    }

    private static XElement Panel(XElement model, XElement child, string heading)
    {
        var result = ModelView(model, child, PanelCss + "margin-bottom:18px;");
        result.Element("Parameters")!.Add(new XElement("Parameter", E("Name", "model_summary"), E("Value", "<h3 class=\"dq-section-title\">" + heading + "</h3>")));
        return result;
    }
    private static XElement ModelView(XElement model, XElement child, string css) => View(model.Element("GUID")!.Value + ":view", "Model", model.Element("Name")!.Value,
        E("ModelGUID", model.Element("GUID")!.Value), P(("model_css", css), ("show_summary_table", "False"), ("show_page_tables", "False")), new XElement("Views", child));
    private static XElement Table(string key, bool paging) => View(key + ":datatable", "Data Table", "Data Table", P(("data_tables_pagination_enabled", paging ? "True" : "False"), ("data_tables_filter_enabled", "False"), ("data_tables_show_information", "False")));
    private static XElement View(string key, string template, string name, params object[] contents) => new("ReportView", E("GUID", Id("view:" + key)), E("Name", name), E("TemplateName", template), contents, E("SortOrder", "1"));
    private static XElement E(string name, string value) => new(name, value);
    private static XElement P(params (string Name, string Value)[] values) => new("Parameters", values.Select(v => new XElement("Parameter", E("Name", v.Name), E("Value", v.Value))));
    private static string Id(string key) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("ATDigital DataQuality:" + key))[..16]).ToString();
    private static string Link(string file, string label) => "<a href=\"SWExecuteReport?path=" + Uri.EscapeDataString("/ATDigital/" + file) + "\" target=\"_blank\" rel=\"noopener\">" + label + "</a>";
    private const string PanelCss = "padding:18px 12px;background:#fff;border:1px solid #e2e8f0;border-radius:14px;min-width:0;";
    private const string ResetScript = """
        $(function () {
            $('#reset_restrictions_button').off('click').on('click', function () {
                var path = '/ATDigital/03-Data Quality.srex';
                if (typeof _main !== 'undefined' && _main.executeReportFromMenu) _main.executeReportFromMenu(path, '', '', 'Asset Data Quality');
                else window.location.href = _urlPrefix + 'SWExecuteReport?path=' + encodeURIComponent(path);
            });
        });
        """;
    private const string Styles = """
        .dq-hero{margin:8px 0 18px}.dq-hero h1{font-size:26px;font-weight:750;color:#173d6e;margin:0 0 7px}.dq-hero p{font-size:13px;color:#65758a}
        .dq-links{display:flex;gap:9px;flex-wrap:wrap;margin-bottom:18px}.dq-links a{font-size:12px;padding:6px 11px;border:1px solid #dce4ef;border-radius:7px;text-decoration:none}
        .dq-kpi .btn{border:1px solid #e2e8f0;border-bottom-width:4px;border-radius:12px;background:white!important;color:#51627a!important;font-size:11px;text-transform:uppercase;min-height:115px}
        .dq-kpi .btn>span{display:none}.dq-kpi strong{display:block;font-size:29px;text-transform:none;line-height:1.1;color:#173d6e}
        .dq-kpi .btn-danger{border-bottom-color:#ef4444}.dq-kpi .btn-danger strong{color:#ef4444}.dq-kpi .btn-warning{border-bottom-color:#f59e0b}.dq-kpi .btn-warning strong{color:#d18c10}
        .dq-kpi .btn-success{border-bottom-color:#16a34a}.dq-kpi .btn-success strong{color:#16a34a}.dq-kpi .btn-primary{border-bottom-color:#2563eb}
        .dq-section-title{font-size:16px;color:#173d6e;font-weight:650;margin:0 0 16px}.dq-status{padding:4px 8px;border-radius:6px;font-weight:600;font-size:11px}
        .dq-balanced{background:#dcfce7;color:#15803d}.dq-mismatch{background:#fee2e2;color:#b91c1c}
        @media(max-width:850px){.dq-card-grid{grid-template-columns:repeat(2,minmax(0,1fr))!important}}
        @media(max-width:400px){.dq-card-grid{grid-template-columns:1fr!important}}
        """;
    private const string CategoryChart = """
        @using System.Data
        @using System.Text.Json
        @{
            Report report = Model;
            ReportModel model = report.CurrentView.ModelView.Model;
            var rows = model.ResultTable.AsEnumerable().Select(r => new { label = r["category"].ToString(), value = Convert.ToDouble(r["completeness"]) }).ToList();
            var chartId = "dq" + Guid.NewGuid().ToString("N");
        }
        <div id="@chartId" style="height:350px;width:100%"></div>
        <script>
        $(function () {
            var data = @Raw(JsonSerializer.Serialize(rows));
            var chart = echarts.init(document.getElementById('@chartId'));
            chart.setOption({ tooltip: { trigger:'axis', valueFormatter:function(v){return v+'% complete';} },
                grid:{containLabel:true,left:6,right:18,top:30,bottom:10},
                xAxis:{type:'category',data:data.map(function(r){return r.label;}),axisLabel:{interval:0,rotate:18,fontSize:10}},
                yAxis:{type:'value',max:100,name:'%'},
                series:[{type:'bar',barMaxWidth:56,data:data.map(function(r){return {value:r.value,itemStyle:{color:r.value>=80?'#16a34a':r.value>=50?'#f59e0b':'#ef4444',borderRadius:[6,6,0,0]}};}),
                    label:{show:true,position:'top',formatter:function(p){return p.value+'%';}}}] });
            window.addEventListener('resize',function(){chart.resize();});
        });
        </script>
        """;
    private const string StatusChart = """
        @using System.Data
        @using System.Text.Json
        @{
            Report report = Model;
            var rows = report.CurrentView.ModelView.Model.ResultTable.AsEnumerable().Select(r => new { name = r["status"].ToString(), value = Convert.ToDouble(r["assets"]) }).ToList();
            var chartId = "dqstatus" + Guid.NewGuid().ToString("N");
        }
        <div id="@chartId" style="height:350px;width:100%"></div>
        <script>
        $(function () {
            var data = @Raw(JsonSerializer.Serialize(rows));
            var total = data.reduce(function(s,r){return s+r.value;},0);
            var chart = echarts.init(document.getElementById('@chartId'));
            chart.setOption({color:['#2563eb','#16a34a','#f59e0b'],
                tooltip:{trigger:'item',formatter:function(p){return p.name+'<br>'+p.value.toLocaleString('en-US')+' assets · '+p.percent+'%';}},
                title:{text:total.toLocaleString('en-US'),subtext:'assets',left:'center',top:'38%',textStyle:{fontSize:25,color:'#173d6e'}},
                legend:{bottom:0,type:'scroll',formatter:function(n){var r=data.find(function(x){return x.name===n;});return n+' — '+(total?Math.round(1000*r.value/total)/10:0)+'%';}},
                series:[{type:'pie',radius:['48%','70%'],center:['50%','45%'],label:{show:false},itemStyle:{borderWidth:3,borderColor:'#fff',borderRadius:5},data:data}]});
            window.addEventListener('resize',function(){chart.resize();});
        });
        </script>
        """;
}
