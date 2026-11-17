using System.Data;
using System.Globalization;
using ClosedXML.Excel;

namespace ATDigital.Desktop;

internal static class ExcelExporter
{
    private static readonly string[] CoreFields = ["slot", "uab", "ubc", "uca", "ua", "ub", "uc", "ia", "ib", "ic", "i_n", "f", "p", "q", "pf"];
    public static string FileName(string bay, DateTime from, DateTime to) => $"BaoCao_VPL_{(bay == "all" ? "TatCa" : bay)}_{from:yyyyMMdd}_{to:yyyyMMdd}.xlsx";

    public static async Task ExportAsync(ReportService service, string bay, DateTime from, DateTime to, string destination, CancellationToken token)
    {
        var bays = bay == "all" ? ReportService.Bays : [bay];
        foreach (var selected in bays) ReportService.Validate(selected, from, to, 30, true);
        var template = Path.Combine(service.RepositoryPath, "Settings", "Templates", "VPL_Template.xlsx");
        if (!File.Exists(template)) throw new FileNotFoundException("Thiếu mẫu VPL_Template.xlsx trong Repository\\Settings\\Templates.", template);
        var tables = new Dictionary<string, DataTable>();
        foreach (var selected in bays)
        {
            token.ThrowIfCancellationRequested();
            var report = await service.ExecuteAsync(selected, from, to, 30, token);
            tables.Add(selected, ReportService.Table(report));
        }
        await Task.Run(() => Write(template, tables, from, to, destination, token), token);
    }
    private static void Write(string template, Dictionary<string, DataTable> tables, DateTime from, DateTime to, string destination, CancellationToken token)
    {
        using var workbook = new XLWorkbook(template);
        foreach (var sheet in workbook.Worksheets.ToArray()) if (!tables.ContainsKey(sheet.Name)) sheet.Delete();
        foreach (var (bay, table) in tables)
        {
            var sheet = workbook.Worksheet(bay);
            var fields = CoreFields.Concat(bay == "132" ? ["oil_temp", "wind_temp", "real_ts"] : new[] { "real_ts" }).ToArray();
            var lastColumn = fields.Length + 1;
            sheet.Cell("D8").Value = from; sheet.Cell("H8").Value = to;
            sheet.Cell("D8").Style.DateFormat.Format = sheet.Cell("H8").Style.DateFormat.Format = "dd/MM/yyyy HH:mm";
            sheet.Cell("C9").Value = bay;
            sheet.Range(7, 2, 7, lastColumn).Merge();
            sheet.Range(9, 3, 11, lastColumn).Merge();
            sheet.Range(7, 2, 7, lastColumn).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            sheet.Range(9, 3, 11, lastColumn).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            sheet.Cell(13, lastColumn).Style = sheet.Cell("P13").Style;
            sheet.Cell(13, lastColumn).Value = "RealTS";
            sheet.Column(lastColumn).Unhide(); sheet.Column(lastColumn).Width = 24;
            sheet.Column(2).Width = Math.Max(sheet.Column(2).Width, 22);
            sheet.Column(4).Width = Math.Max(sheet.Column(4).Width, 16);
            sheet.Column(8).Width = Math.Max(sheet.Column(8).Width, 16);
            for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                token.ThrowIfCancellationRequested();
                var rowNumber = 14 + rowIndex;
                if (rowIndex > 0) sheet.Range(14, 2, 14, lastColumn).CopyTo(sheet.Cell(rowNumber, 2));
                sheet.Row(rowNumber).Height = Math.Max(18, sheet.Row(14).Height);
                for (var fieldIndex = 0; fieldIndex < fields.Length; fieldIndex++)
                {
                    var name = fields[fieldIndex]; var cell = sheet.Cell(rowNumber, fieldIndex + 2); var value = table.Rows[rowIndex][name];
                    if (name == "real_ts") { cell.Style = sheet.Cell(rowNumber, 2).Style; cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; }
                    cell.Clear(XLClearOptions.Contents);
                    if (value is not DBNull && value is not null)
                    {
                        if (value is DateTime date) cell.Value = VplTime.Local(date);
                        else cell.Value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    }
                    cell.Style.NumberFormat.Format = name == "real_ts" ? "dd/MM/yyyy HH:mm:ss" : name == "slot" ? "dd/MM/yyyy HH:mm" : name == "pf" ? "0.000" : name.StartsWith('i') ? "0.0" : "0.00";
                    cell.Style.Font.FontColor = XLColor.Black;
                }
            }
            sheet.SheetView.FreezeRows(13);
            sheet.PageSetup.PrintAreas.Clear(); sheet.PageSetup.PrintAreas.Add(7, 2, Math.Max(14, 13 + table.Rows.Count), lastColumn);
            sheet.PageSetup.SetRowsToRepeatAtTop(7, 13);
        }
        token.ThrowIfCancellationRequested();
        destination = Path.GetFullPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp.xlsx";
        try
        {
            workbook.SaveAs(temporary);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
