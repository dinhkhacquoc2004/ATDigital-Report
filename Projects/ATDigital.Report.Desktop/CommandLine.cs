using System.Diagnostics;
using System.Globalization;
using ClosedXML.Excel;
using Seal.Model;

namespace ATDigital.Desktop;

internal static class CommandLine
{
    public static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        if (index < 0) return null;
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--")) throw new ArgumentException($"Thiếu giá trị {name}.");
        return args[index + 1];
    }
    public static async Task<int> RunAsync(ReportService service, string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        if (args.Contains("--verify")) return await VerifyAsync(service, Option(args, "--out") ?? Path.Combine(AppSettings.DataDirectory, "temp"), cancellation.Token);
        var bay = Option(args, "--bay") ?? "all";
        DateTime from, to;
        if (Option(args, "--date") is string date)
        {
            if (date != "yesterday") throw new ArgumentException("--date hỗ trợ yesterday (theo giờ Việt Nam).");
            to = VplTime.Now.Date; from = to.AddDays(-1);
        }
        else
        {
            from = DateTime.Parse(Option(args, "--from") ?? throw new ArgumentException("Cần --date yesterday hoặc --from/--to."), CultureInfo.InvariantCulture);
            to = DateTime.Parse(Option(args, "--to") ?? throw new ArgumentException("Thiếu --to."), CultureInfo.InvariantCulture);
        }
        var path = Path.GetFullPath(Option(args, "--out") ?? throw new ArgumentException("Thiếu --out."));
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(path, ExcelExporter.FileName(bay, from, to));
        await ExcelExporter.ExportAsync(service, bay, from, to, path, cancellation.Token);
        Console.WriteLine(path); return 0;
    }
    public static void AttachExport(MainForm main, ReportService service)
    {
        main.ExportRequested += async (bay, from, to, token) =>
        {
            using var dialog = new SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = ExcelExporter.FileName(bay, from, to), InitialDirectory = Path.Combine(AppSettings.DataDirectory, "exports"), AddExtension = true, DefaultExt = "xlsx", OverwritePrompt = true };
            if (dialog.ShowDialog(main) != DialogResult.OK) throw new OperationCanceledException(token);
            await ExcelExporter.ExportAsync(service, bay, from, to, dialog.FileName, token);
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        };
    }
    private static async Task<int> VerifyAsync(ReportService service, string output, CancellationToken token)
    {
        Directory.CreateDirectory(output);
        var lines = new List<string>();
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FAIL: " + message);
            lines.Add("PASS: " + message); Console.WriteLine(lines[^1]);
        }
        try
        {
            var from = new DateTime(2026, 8, 8); var to = from.AddDays(2);
            Check(VplTime.ToUtcTicks(from) == 639217188000000000L, "Vietnam midnight converts to UTC ticks independently of workstation timezone");
            foreach (var bay in ReportService.Bays)
            {
                var report = await service.ExecuteAsync(bay, from, to, 30, token);
                var table = ReportService.Table(report);
                Check(table.Rows.Count == 96, $"bay {bay}: {table.Rows.Count} half-hour rows");
                var range = await service.GetDataRangeAsync(bay, token);
                Check(range is not null && range.Value.First < from && range.Value.Last >= to, $"bay {bay}: available measurement dates contain the verification period");
                if (bay == "132")
                {
                    Check(Convert.ToDouble(table.Rows[0]["oil_temp"]) == 30 && Convert.ToDouble(table.Rows[0]["wind_temp"]) == 34, "132 first row: Oil=30, Wind=34");
                    Check(((DateTime)table.Rows[0]["real_ts"]).ToString("HH:mm:ss") == "00:00:53", "132 first RealTS=00:00:53");
                    Check(((DateTime)table.Rows[1]["real_ts"]).ToString("HH:mm:ss") == "00:30:53", "132 second RealTS=00:30:53");
                    new ReportExecution { Report = report }.GenerateHTMLResult(false, Path.Combine(output, "dashboard-132.html"));
                }
                if (bay == "402") Check(table.Rows[0].IsNull("ua") && table.Rows[0].IsNull("real_ts"), "402 missing slots retain DBNull");
            }
            foreach (var bay in new[] { "132", "402" })
            {
                var empty = await service.ExecuteAsync(bay, new DateTime(2026, 11, 1), new DateTime(2026, 11, 2), 30, token);
                var table = ReportService.Table(empty);
                Check(table.Rows.Count == 48 && table.Rows.Cast<System.Data.DataRow>().All(r => r.IsNull("real_ts") && r.IsNull("ua")), $"bay {bay}: empty period keeps 48 blank slots without fabricated measurements");
                var html = new ReportExecution { Report = empty }.GenerateHTMLResult(false, Path.Combine(output, $"empty-{bay}.html"));
                Check(File.ReadAllText(html).Split("data-vpl-empty-chart=\"true\"").Length - 1 == (bay == "132" ? 5 : 4), $"bay {bay}: empty period retains every chart frame");
            }
            var overview = service.LoadOverview(from, from.AddDays(1));
            overview.ExecutionContext = ReportExecutionContext.TaskScheduler;
            var overviewExecution = new ReportExecution { Report = overview }; overviewExecution.Execute();
            while (overview.IsExecuting) await Task.Delay(100, token);
            Check(!overview.HasErrors && overview.Models[0].ResultTable.Rows.Count == 6, "overview has six KPI rows, including bays with no readings");
            var overviewHtml = overviewExecution.GenerateHTMLResult(false, Path.Combine(output, "overview.html"));
            Check(File.ReadAllText(overviewHtml).Contains("vpl://bay/132"), "overview cards link to bay dashboards");
            var annotated = await service.ExecuteAsync("132", from, to, 30, token);
            var events = annotated.Models.Single(m => m.Name == "Sự kiện").ResultTable;
            Check(events.Rows.Count == 0, "provided dump contains no Annotations rows");
            var eventRow = events.NewRow(); eventRow["ticks"] = VplTime.ToUtcTicks(from.AddHours(1)); eventRow["ts_local"] = from.AddHours(1); eventRow["title"] = "VPL event check"; eventRow["contents"] = "<script>unsafe</script>"; events.Rows.Add(eventRow);
            var eventHtml = new ReportExecution { Report = annotated }.GenerateHTMLResult(false, Path.Combine(output, "annotations-check.html"));
            var eventText = File.ReadAllText(eventHtml);
            Check(eventText.Contains("VPL event check") && eventText.Contains("markLine") && !eventText.Contains("<script>unsafe</script>"), "in-memory annotation renders as an escaped markLine; DB unchanged");
            var rejected = false;
            try { ReportService.Validate("132", from, from.AddDays(32), 30, true); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "exports over 31 days rejected");
            var wrongRange = false;
            try { ReportService.Validate("132", from, from, 30); } catch (ArgumentException) { wrongRange = true; }
            Check(wrongRange, "empty time ranges rejected");
            var oldSettings = service.Settings; var oldConnection = service.ConnectionString;
            try
            {
                service.Settings = oldSettings with { Port = 1 }; service.ConnectionString = service.Settings.ConnectionString();
                try { await service.TestConnectionAsync(token); throw new InvalidOperationException("Unexpected DB connection at port 1"); }
                catch (InvalidOperationException e) { Check(e.Message.StartsWith("Không kết nối được DB MEAS tại"), "unavailable DB returns clear host:port error without UI crash"); }
            }
            finally { service.Settings = oldSettings; service.ConnectionString = oldConnection; }
            using (var cancel = new CancellationTokenSource())
            {
                var report = service.Load("132", from, to, 30);
                report.Models[0].Table.Sql = "SELECT pg_sleep(10), x.* FROM (" + report.Models[0].Table.Sql + ") x";
                var execution = new ReportExecution { Report = report };
                report.ExecutionContext = ReportExecutionContext.TaskScheduler; execution.Execute();
                await Task.Delay(300, token); ReportService.Cancel(report);
                var watch = Stopwatch.StartNew();
                while (report.IsExecuting && watch.Elapsed < TimeSpan.FromSeconds(8)) await Task.Delay(100, token);
                Check(!report.IsExecuting && report.Cancel, "Seal cancellation interrupts a delayed read query");
            }
            var template = Path.Combine(service.RepositoryPath, "Settings", "Templates", "VPL_Template.xlsx");
            if (File.Exists(template))
            {
                var path = Path.Combine(output, ExcelExporter.FileName("132", from, from.AddDays(1)));
                await ExcelExporter.ExportAsync(service, "132", from, from.AddDays(1), path, token);
                using var workbook = new XLWorkbook(path);
                var sheet = workbook.Worksheet("132");
                Check(workbook.Worksheets.Count == 1 && sheet.LastRowUsed()!.RowNumber() == 61, "Excel: one sheet, 48 data rows starting at row 14");
                Check(sheet.Cell("Q14").GetDouble() == 30 && sheet.Cell("R14").GetDouble() == 34 && sheet.Cell("S14").GetDateTime().ToString("HH:mm:ss") == "00:00:53", "Excel read-back: Q14=30, R14=34, S14=00:00:53");
                var allPath = Path.Combine(output, ExcelExporter.FileName("all", from, from.AddDays(1)));
                await ExcelExporter.ExportAsync(service, "all", from, from.AddDays(1), allPath, token);
                using var all = new XLWorkbook(allPath);
                Check(all.Worksheets.Count == 6 && all.Worksheet("402").Cell("C14").IsEmpty(), "all-bay export: six sheets; missing numeric value stays blank");
            }
            File.WriteAllLines(Path.Combine(output, "verification.log"), lines); return 0;
        }
        catch (Exception error)
        {
            lines.Add("FAIL: " + error); File.WriteAllLines(Path.Combine(output, "verification.log"), lines); throw;
        }
    }
}
