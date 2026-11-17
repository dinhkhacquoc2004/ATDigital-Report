using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Seal.Model;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] != "--dashboards-only"))
    throw new ArgumentException("Usage: ATDigital.ReportSetup <Repository path> [--dashboards-only]");
var repository = Repository.Create(Path.GetFullPath(args[0]));
var source = repository.Sources.Single(item => item.Name == "ATDigital Report");
if (args.Length == 2)
{
    DashboardReports.Generate(repository, source);
    return;
}
using var connection = source.GetOpenConnection();
var tables = new List<TableDefinition>();
using (var command = connection.CreateCommand())
{
    command.CommandText = """
        SELECT c.table_schema, c.table_name, t.table_type, c.column_name, c.data_type
        FROM information_schema.columns c
        JOIN information_schema.tables t
          ON t.table_schema = c.table_schema AND t.table_name = c.table_name
        WHERE c.table_schema NOT IN ('information_schema', 'pg_catalog')
          AND c.table_schema NOT LIKE 'pg_%'
          AND t.table_type IN ('BASE TABLE', 'VIEW')
        ORDER BY c.table_schema, c.table_name, c.ordinal_position
        """;
    using var reader = command.ExecuteReader();
    while (reader.Read())
    {
        var table = tables.LastOrDefault();
        if (table is null || table.Schema != reader.GetString(0) || table.Name != reader.GetString(1))
        {
            table = new(reader.GetString(0), reader.GetString(1), reader.GetString(2));
            tables.Add(table);
        }
        table.Columns.Add(new(reader.GetString(3), reader.GetString(4)));
    }
}
if (tables.Count == 0) throw new InvalidOperationException("The source has no readable tables or views.");

var outputDirectory = Path.Combine(repository.ReportsFolder, "ATDigital");
var detailsDirectory = Path.Combine(outputDirectory, "Du lieu PostgreSQL");
Directory.CreateDirectory(detailsDirectory);
var summaryRows = new List<string>();
var maskedColumns = new List<string>();
foreach (var table in tables)
{
    string filename = table.Schema + "." + table.Name + ".srex";
    if (filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        throw new InvalidOperationException($"Unsupported report filename for {table.Schema}.{table.Name}");
    string reportPath = "/ATDigital/Du lieu PostgreSQL/" + filename;
    string key = "table:" + table.Schema + "." + table.Name;
    string qualifiedTable = QuoteIdentifier(table.Schema) + "." + QuoteIdentifier(table.Name);
    var displayColumns = new List<(string Name, string Type)>();
    var expressions = new List<string>();
    var searchColumns = new List<string>();
    foreach (var column in table.Columns)
    {
        string field = "t." + QuoteIdentifier(column.Name);
        bool sensitive = IsSensitive(table.Name, column.Name);
        string expression = sensitive
            ? $"CASE WHEN {field} IS NULL THEN NULL ELSE '[DA AN]' END"
            : column.Type == "bytea" ? $"encode({field}, 'hex')" : field + "::text";
        expressions.Add(expression + " AS " + QuoteIdentifier(column.Name));
        displayColumns.Add((column.Name, "Text"));
        if (sensitive) maskedColumns.Add(table.Schema + "." + table.Name + "." + column.Name);
        else if (column.Type != "bytea") searchColumns.Add(field + "::text");
    }
    string search = searchColumns.Count > 0
        ? $"({{CommonValue_Search}} = '' OR concat_ws(' ', {string.Join(", ", searchColumns)}) ILIKE '%' || {{CommonValue_Search}} || '%')"
        : "TRUE";
    string order = table.Kind == "BASE TABLE" ? "t.ctid" : string.Join(", ", table.Columns.Select(c => "t." + QuoteIdentifier(c.Name) + "::text"));
    // A distinct position keeps Seal's pivot table from merging identical database rows.
    string rowNumberColumn = "_atdigital_row_number";
    while (table.Columns.Any(c => c.Name == rowNumberColumn)) rowNumberColumn += "_";
    expressions.Insert(0, $"row_number() OVER (ORDER BY {order}) AS {QuoteIdentifier(rowNumberColumn)}");
    displayColumns.Insert(0, (rowNumberColumn, "Numeric"));
    string dataSql = $"SELECT\n  {string.Join(",\n  ", expressions)}\nFROM {qualifiedTable} t\nWHERE {search}\nORDER BY {order}\nLIMIT LEAST(500, GREATEST(1, {{CommonValue_PageSize}}))\nOFFSET (GREATEST(1, {{CommonValue_Page}}) - 1) * LEAST(500, GREATEST(1, {{CommonValue_PageSize}}))";
    string countSql = $"SELECT COUNT(*)::text AS total_records, CURRENT_TIMESTAMP::text AS queried_at FROM {qualifiedTable}";
    var countModel = CreateModel(key + ":count", "Tong so ban ghi", countSql,
        [("total_records", "Text"), ("queried_at", "Text")]);
    var dataModel = CreateModel(key + ":data", table.Name, dataSql, displayColumns);
    dataModel.Add(new XElement("CommonRestrictions",
        CommonValue(key + ":search", "Search", "Tìm trong dữ liệu", "Text", ""),
        CommonValue(key + ":page", "Page", "Trang dữ liệu (từ 1)", "Numeric", "1"),
        CommonValue(key + ":size", "PageSize", "Số dòng mỗi lần tải (1–500)", "Numeric", "100")));
    string note = "Đọc trực tiếp từ PostgreSQL. Tổng số bản ghi tính trước khi tìm kiếm. " +
        "Để xem tiếp: đổi Trang dữ liệu rồi bấm Execute. Số dòng tối đa mỗi lần tải là 500. " +
        "Các giá trị được giữ ở dạng văn bản để xem đầy đủ độ chính xác và kiểu dữ liệu gốc; " +
        "mọi giá trị status đều được giữ nguyên. Cột mật khẩu/token được che bằng [DA AN].";
    SaveReport(Path.Combine(detailsDirectory, filename), key, table.Schema + "." + table.Name, note,
        [countModel, dataModel]);
    string link = "<a target=\"_blank\" rel=\"noopener\" href=\"SWExecuteReport?path=" + Uri.EscapeDataString(reportPath) + "\">Xem dữ liệu</a>";
    summaryRows.Add($"SELECT {SqlLiteral(table.Schema)}::text AS schema_name, {SqlLiteral(table.Name)}::text AS table_name, COUNT(*)::bigint AS record_count, {table.Columns.Count}::bigint AS column_count, {SqlLiteral(link)}::text AS open_data FROM {qualifiedTable}");
}
var overviewModel = CreateModel("overview:data", "Toan bo bang trong database", string.Join("\nUNION ALL\n", summaryRows),
    [("schema_name", "Text"), ("table_name", "Text"), ("record_count", "Numeric"), ("column_count", "Numeric"), ("open_data", "Text")]);
var overview = Path.Combine(outputDirectory, "00-Tong quan du lieu.srex");
SaveReport(overview, "overview", "ATDigital — Toàn bộ dữ liệu PostgreSQL",
    "Mỗi lần Execute, báo cáo đếm trực tiếp số bản ghi của tất cả bảng/view được tài khoản DB cho phép đọc. " +
    "Bấm Xem dữ liệu để mở báo cáo của từng bảng; dùng ô tìm kiếm và Trang dữ liệu để xem tiếp. " +
    "Số bản ghi bao gồm mọi giá trị status, chưa áp dụng quy tắc xóa mềm của ứng dụng nghiệp vụ.", [overviewModel]);
DashboardReports.Generate(repository, source);
Console.WriteLine(JsonSerializer.Serialize(new { Status = "PASS", Tables = tables.Count,
    Reports = tables.Count + 4, MaskedColumns = maskedColumns, Overview = overview }));

XElement CreateModel(string key, string name, string sql, IEnumerable<(string Name, string Type)> columns)
{
    var columnList = columns.ToList();
    var elements = new XElement("Elements", columnList.Select(c => new XElement("ReportElement",
        Element("GUID", Id(key + ":element:" + c.Name)), Element("Name", c.Name),
        Element("DisplayName", Label(c.Name)), Element("Type", c.Type), Element("PivotPosition", "Row"),
        c.Type == "Numeric" ? Element("NumericStandardFormat", "Numeric0") : null,
        Element("ContainsHtml", key == "overview:data" && c.Name == "open_data" ? "true" : "false"),
        Element("MetaColumnGUID", Id(key + ":column:" + c.Name)))));
    var metadataColumns = new XElement("Columns", columnList.Select((c, i) => new XElement("MetaColumn",
        Element("GUID", Id(key + ":column:" + c.Name)), Element("Name", c.Name), Element("Type", c.Type),
        Element("Category", name), Element("DisplayName", Label(c.Name)), Element("DisplayOrder", (i + 1).ToString()))));
    var table = new XElement("Table", Element("GUID", Id(key + ":table")), Element("Sql", sql),
        Element("Alias", "Master"), Element("KeepColumnNames", "true"), Element("DynamicColumns", "true"), metadataColumns);
    return new XElement("ReportModel", Element("GUID", Id(key)), Element("Name", name),
        Element("SourceGUID", Id("source")), Element("Alias", "Master"), Element("KeepColNames", "true"),
        Element("UseRawSQL", "true"), Element("UseSelectDistinct", "false"), Element("CommandTimeout", "60"),
        elements, table);
}

void SaveReport(string path, string key, string title, string note, IReadOnlyList<XElement> models)
{
    var modelViews = new XElement("Views");
    for (int index = 0; index < models.Count; index++)
    {
        var model = models[index];
        var dataTableView = new XElement("ReportView", Element("GUID", Id(key + ":datatable:" + index)),
            Element("Name", "Data Table"), Element("TemplateName", "Data Table"),
            Parameters(("data_tables_pagination_size", "25")), Element("SortOrder", "1"));
        modelViews.Add(new XElement("ReportView", Element("GUID", Id(key + ":modelview:" + index)),
            Element("Name", model.Element("Name")!.Value), new XElement("Views", dataTableView),
            Element("TemplateName", "Model"), Element("ModelGUID", model.Element("GUID")!.Value),
            Element("SortOrder", (index + 1).ToString())));
    }
    var rootView = new XElement("ReportView", Element("GUID", Id(key + ":view")), Element("Name", title),
        modelViews,
        Element("TemplateName", "Report"), Parameters(("report_description", note), ("report_summary", note),
            (Parameter.ForceExecutionParameter, "True")), Element("SortOrder", "0"));
    var report = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("Report",
        Element("GUID", Id(key + ":report")), Element("DisplayName", title), Element("ViewGUID", Id(key + ":view")),
        new XElement("Sources", new XElement("ReportSource", Element("GUID", Id("source")),
            Element("Name", "ATDigital Report (Repository)"), Element("ConnectionGUID", source.ConnectionGUID),
            Element("MetaSourceGUID", source.GUID))), new XElement("Models", models),
        new XElement("Views", rootView), Element("Cancel", "false")));
    report.Save(path);
}

static XElement CommonValue(string key, string name, string label, string type, string value) =>
    new("ReportRestriction", Element("GUID", Id(key)), Element("Name", name), Element("DisplayName", label),
        Element("Type", type), Element("TypeEd", type), Element("TypeRe", type),
        Element("Prompt", "PromptOneValue"), Element("Operator", "ValueOnly"),
        Element("OperatorStyle", "NotModifiable"), Element("Value1", value));
static XElement Parameters(params (string Name, string Value)[] values) => new("Parameters",
    values.Select(v => new XElement("Parameter", Element("Name", v.Name), Element("Value", v.Value))));
static XElement Element(string name, string value) => new(name, value);
static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
static string SqlLiteral(string value) => "'" + value.Replace("'", "''") + "'";
static string Id(string key) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("ATDigital Reports:" + key))[..16]).ToString();
static bool IsSensitive(string table, string column) =>
    (!column.EndsWith("_validity", StringComparison.OrdinalIgnoreCase) &&
     Regex.IsMatch(column, "password|passwd|secret|token|credential|private.?key", RegexOptions.IgnoreCase)) ||
    (table.StartsWith("oauth_", StringComparison.OrdinalIgnoreCase) &&
     Regex.IsMatch(column, "^(code|authentication|additional_information)$", RegexOptions.IgnoreCase));
static string Label(string name) => name switch {
    "schema_name" => "Schema", "table_name" => "Bảng dữ liệu", "record_count" => "Số bản ghi",
    "column_count" => "Số cột", "open_data" => "Mở dữ liệu", "total_records" => "Tổng số bản ghi của bảng",
    "queried_at" => "Thời điểm truy vấn (theo DB)",
    _ when name.StartsWith("_atdigital_row_number", StringComparison.Ordinal) => "STT (sau khi tìm kiếm)", _ => name
};
sealed record ColumnDefinition(string Name, string Type);
sealed record TableDefinition(string Schema, string Name, string Kind)
{
    public List<ColumnDefinition> Columns { get; } = [];
}
