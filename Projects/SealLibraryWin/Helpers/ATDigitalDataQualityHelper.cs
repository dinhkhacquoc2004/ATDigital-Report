using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Seal.Model;

namespace Seal.Helpers
{
    /// <summary>Calculates ATDigital quality measurements from PostgreSQL for native Seal report models.</summary>
    public static class ATDigitalDataQualityHelper
    {
        private static readonly ConditionalWeakTable<Report, State> States = new ConditionalWeakTable<Report, State>();
        private static readonly string[] FilterNames = { "orgId", "voltageLevel", "manufacturerId", "assetClass", "status" };
        private static readonly string[] OptionNames = { "organisations", "voltageLevels", "manufacturers", "assetClasses", "statuses" };

        private sealed class State
        {
            public readonly object Gate = new object();
            public string Key;
            public JsonElement Data;
        }

        /// <summary>Clears measurements when a report is initialized.</summary>
        public static void Reset(Report report)
        {
            var state = States.GetValue(report, _ => new State());
            lock (state.Gate) { state.Key = null; state.Data = default; }
        }

        /// <summary>Reads available filter choices without persisting report measurements.</summary>
        public static JsonElement GetOptions(Repository repository)
        {
            return ReadDatabase(repository, new Dictionary<string, string>()).GetProperty("filters");
        }

        /// <summary>Replaces the model's result table after its schema-only SELECT.</summary>
        public static void LoadModel(ReportModel model, string section)
        {
            var data = GetSnapshot(model.Report);
            var table = new DataTable(model.Name) { Locale = CultureInfo.InvariantCulture };
            if (section.StartsWith("card:", StringComparison.Ordinal))
            {
                table.Columns.Add("scope", typeof(string));
                table.Columns.Add("value", typeof(double));
                table.Rows.Add("Live data", Number(data.GetProperty("cards"), section.Substring(5)));
            }
            else if (section == "categories")
            {
                table.Columns.Add("category", typeof(string)); table.Columns.Add("completeness", typeof(double));
                foreach (var row in data.GetProperty("completenessByCategory").EnumerateArray())
                    table.Rows.Add(Text(row, "label"), Number(row, "value"));
            }
            else if (section == "statuses")
            {
                table.Columns.Add("status", typeof(string)); table.Columns.Add("assets", typeof(double));
                foreach (var row in data.GetProperty("statusDistribution").EnumerateArray())
                    table.Rows.Add(Text(row, "label"), Number(row, "value"));
            }
            else if (section == "phases")
            {
                table.Columns.Add("asset_class", typeof(string));
                foreach (var name in new[] { "phase_a", "phase_b", "phase_c" }) table.Columns.Add(name, typeof(double));
                table.Columns.Add("quality_status", typeof(string));
                foreach (var row in data.GetProperty("phaseBalance").EnumerateArray())
                    table.Rows.Add(Text(row, "assetClass"), Number(row, "phaseA"), Number(row, "phaseB"), Number(row, "phaseC"), StatusHtml(Text(row, "status")));
            }
            else if (section.StartsWith("missing:", StringComparison.Ordinal))
            {
                table.Columns.Add("field", typeof(string)); table.Columns.Add("category", typeof(string));
                table.Columns.Add("missing_count", typeof(string)); table.Columns.Add("missing_pct", typeof(double));
                foreach (var row in data.GetProperty("missingKeyFields").EnumerateArray())
                    if (Text(row, "assetClass") == section.Substring(8))
                        table.Rows.Add(Text(row, "field"), Text(row, "category"),
                            Number(row, "missing").ToString("N0", CultureInfo.InvariantCulture) + " / " + Number(row, "total").ToString("N0", CultureInfo.InvariantCulture), Number(row, "missingPct"));
            }
            else throw new ArgumentException("Unknown Data Quality section: " + section);
            model.ResultTable = table;
        }

        private static JsonElement GetSnapshot(Report report)
        {
            var state = States.GetValue(report, _ => new State());
            lock (state.Gate)
            {
                var filters = ReadFilters(report);
                string stamp = report.ExecutionStartDate.Ticks.ToString(CultureInfo.InvariantCulture) + ":";
                string key = stamp + Query(filters);
                if (state.Key == key && state.Data.ValueKind != JsonValueKind.Undefined) return state.Data;

                var snapshot = ReadDatabase(report.Repository, filters);
                var options = snapshot.GetProperty("filters");
                bool changed = false;
                for (int i = 0; i < FilterNames.Length; i++)
                {
                    if (!filters.TryGetValue(FilterNames[i], out var selected) || selected.Length == 0) continue;
                    bool valid = options.GetProperty(OptionNames[i]).EnumerateArray().Any(v => Text(v, "value") == selected);
                    if (!valid)
                    {
                        filters.Remove(FilterNames[i]); changed = true;
                        foreach (var restriction in report.Models.SelectMany(m => m.CommonRestrictions)
                            .Concat(report.ExecutionCommonRestrictions).Where(r => r.Name == FilterNames[i]))
                        { restriction.EnumValues.Clear(); restriction.EnumValues.Add(""); restriction.Value1 = ""; }
                    }
                }
                if (changed)
                {
                    snapshot = ReadDatabase(report.Repository, filters);
                    options = snapshot.GetProperty("filters");
                }
                RefreshEnums(report, options);
                var data = snapshot.GetProperty("dataQuality");
                foreach (var required in new[] { "cards", "completenessByCategory", "statusDistribution", "phaseBalance", "missingKeyFields" })
                    if (!data.TryGetProperty(required, out _)) throw new InvalidDataException("Data Quality response is missing " + required);
                state.Key = stamp + Query(filters); state.Data = data;
                return data;
            }
        }

        private static Dictionary<string, string> ReadFilters(Report report)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in FilterNames)
            {
                var restriction = report.ExecutionCommonRestrictions.FirstOrDefault(r => r.Name == name);
                if (restriction == null) continue;
                string value = restriction.EnumValues.FirstOrDefault() ?? restriction.Value1 ?? "";
                if (!string.IsNullOrEmpty(value)) result[name] = value;
            }
            return result;
        }

        private static void RefreshEnums(Report report, JsonElement options)
        {
            for (int i = 0; i < FilterNames.Length; i++)
            {
                var values = new List<MetaEV> { new MetaEV { Id = "", Val = "All", HtmlId = "0" } };
                foreach (var option in options.GetProperty(OptionNames[i]).EnumerateArray())
                    values.Add(new MetaEV { Id = Text(option, "value"),
                        Val = Text(option, "label") + " (" + Number(option, "count").ToString("N0", CultureInfo.InvariantCulture) + ")",
                        HtmlId = values.Count.ToString(CultureInfo.InvariantCulture) });
                foreach (var source in report.Sources)
                    foreach (var list in source.MetaData.Enums.Where(e => e.Name == "DQ_" + FilterNames[i])) list.Values = values;
            }
        }

        private static JsonElement ReadDatabase(Repository repository, Dictionary<string, string> filters)
        {
            string settingsPath = Path.Combine(repository.RepositoryPath, "Settings", "ATDigital.DataQuality.json");
            using var settings = JsonDocument.Parse(File.ReadAllText(settingsPath));
            string sourceName = settings.RootElement.GetProperty("SourceName").GetString();
            var source = repository.Sources.SingleOrDefault(s => s.Name == sourceName)
                ?? throw new InvalidDataException("Data Quality source was not found in the Repository: " + sourceName);
            string sql = File.ReadAllText(Path.Combine(repository.RepositoryPath, "Settings", "ATDigital.DataQuality.sql"));
            using var connection = source.GetOpenConnection();
            using var transaction = connection.BeginTransaction(IsolationLevel.RepeatableRead);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = 30;
            // Enforce read-only access even if the Repository connection is later changed.
            // JIT compilation costs more than this aggregation on the reporting dataset.
            command.CommandText = "SET TRANSACTION READ ONLY; SET LOCAL jit = off";
            command.ExecuteNonQuery();
            command.CommandText = sql;
            foreach (var name in FilterNames)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                parameter.DbType = DbType.String;
                parameter.Value = filters.TryGetValue(name, out var value) ? value : "";
                command.Parameters.Add(parameter);
            }
            string result = Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            transaction.Commit();
            using var document = JsonDocument.Parse(result);
            return document.RootElement.Clone();
        }

        private static string Query(Dictionary<string, string> filters) => string.Join("&", FilterNames.Where(filters.ContainsKey)
            .Where(k => !string.IsNullOrEmpty(filters[k])).Select(k => Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(filters[k])));
        private static double Number(JsonElement element, string name) => element.GetProperty(name).ValueKind == JsonValueKind.Null ? 0 : element.GetProperty(name).GetDouble();
        private static string Text(JsonElement element, string name) => element.GetProperty(name).ValueKind == JsonValueKind.String ? element.GetProperty(name).GetString() ?? "" : element.GetProperty(name).ToString();
        private static string StatusHtml(string status) => "<span class=\"dq-status " + (status == "Balanced" ? "dq-balanced" : "dq-mismatch") + "\">" + WebUtility.HtmlEncode(status) + "</span>";
    }
}
