using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Seal.Model;

namespace Seal.Helpers
{
    /// <summary>Applies the technical filters for the ATDigital transformer list.</summary>
    public static class ATDigitalTransformerFilters
    {
        private const string RestrictionName = "TransformerTechnicalFilters";
        private const string Winding = "YN|ZN|D|Y|Z";
        private const string Clock = "1[01]|[0-9]";
        private static readonly Regex LegacyVector = new Regex(
            $"^(?:(?<prim>{Winding})(?:0)?(?:(?<sec>{Winding}|a)(?<secClock>{Clock}))?|YYNA)" +
            $"(?:(?<tert>{Winding})(?<tertClock>{Clock}))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly string[] TextFields = { "ratio", "primVector", "secVector", "tertVector", "tapConfiguration" };

        /// <summary>A filter choice and the number of transformers it matches.</summary>
        /// <param name="Value">The displayed filter value.</param>
        /// <param name="Count">The number of transformers in the scope of the other filters.</param>
        /// <param name="Selected">Whether the choice is active.</param>
        public sealed record Option(string Value, int Count, bool Selected);

        /// <summary>The filter controls and count for the current report execution.</summary>
        /// <param name="Options">The available and selected choices for each field.</param>
        /// <param name="HasTertiary">Whether the common filter scope includes a tertiary winding.</param>
        /// <param name="Total">The number of rows matching all filters.</param>
        /// <param name="Tolerance">The submitted Uk% tolerance.</param>
        /// <param name="Error">The validation message, if any.</param>
        public sealed record Result(Dictionary<string, Option[]> Options, bool HasTertiary, int Total, string Tolerance, string Error);

        private sealed record Entry(DataRow Row, string[] Values, decimal[] Uk, bool HasTertiary);

        /// <summary>Reads the filter state created when the list model finished loading.</summary>
        public static Result GetResult(Report report)
        {
            var model = report.ExecutionModels.FirstOrDefault(m => m.AllExecutionRestrictions.Any(r => r.Name == RestrictionName));
            return model?.ResultTable?.ExtendedProperties[RestrictionName] as Result;
        }

        /// <summary>Filters the loaded list and attaches the counts used by the report view.</summary>
        public static void Apply(ReportModel model)
        {
            var restriction = model.AllExecutionRestrictions.Single(r => r.Name == RestrictionName);
            var input = ReadSelections(restriction.Value1);
            var entries = model.ResultTable.AsEnumerable().Select(ReadEntry).ToArray();
            bool hasTertiary = entries.Any(entry => entry.HasTertiary);
            if (!hasTertiary && input.Remove("tertVector"))
                restriction.Value1 = JsonSerializer.Serialize(input);

            var selections = TextFields.Select(field => new HashSet<string>(
                Values(input, field).Where(value => !string.IsNullOrWhiteSpace(value)), StringComparer.Ordinal)).ToArray();
            var ukSelection = Values(input, "ukValue").Select(ParseDecimal).OfType<decimal>().ToHashSet();
            string toleranceText = ukSelection.Count == 0 ? "" : Values(input, "ukTolerance").FirstOrDefault() ?? "";
            decimal? parsedTolerance = ParseDecimal(toleranceText);
            bool invalidTolerance = toleranceText.Length > 0 && (parsedTolerance == null || parsedTolerance < 0);
            decimal tolerance = invalidTolerance ? 0m : parsedTolerance ?? 0m;

            var textCounts = selections.Select(selected => selected.ToDictionary(value => value, _ => 0)).ToArray();
            var ukScope = new List<decimal[]>();
            var filtered = model.ResultTable.Clone();
            foreach (var entry in entries)
            {
                int mismatches = 0;
                int unmatchedField = -1;
                for (int i = 0; i < TextFields.Length; i++)
                {
                    if (selections[i].Count == 0 || selections[i].Contains(entry.Values[i])) continue;
                    mismatches++;
                    unmatchedField = i;
                }

                bool matchesUk = ukSelection.Count == 0 || entry.Uk.Any(value => ukSelection.Any(target =>
                    value >= Lower(target, tolerance) && value <= Upper(target, tolerance)));
                if (matchesUk && mismatches <= 1)
                {
                    for (int i = 0; i < TextFields.Length; i++)
                    {
                        string value = entry.Values[i];
                        if (value != null && (mismatches == 0 || unmatchedField == i))
                            textCounts[i][value] = textCounts[i].GetValueOrDefault(value) + 1;
                    }
                }
                if (mismatches != 0) continue;

                ukScope.Add(entry.Uk);
                if (matchesUk && !invalidTolerance) filtered.ImportRow(entry.Row);
            }

            var options = TextFields.Select((field, index) => (field, index)).ToDictionary(
                item => item.field,
                item => textCounts[item.index].OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new Option(pair.Key, pair.Value, selections[item.index].Contains(pair.Key))).ToArray());
            options["ukValue"] = UkOptions(ukScope, ukSelection, tolerance);
            filtered.ExtendedProperties[RestrictionName] = new Result(options, hasTertiary, filtered.Rows.Count, toleranceText,
                invalidTolerance ? "Nhập sai số Uk% lớn hơn hoặc bằng 0." : "");
            model.ResultTable = filtered;
        }

        private static Option[] UkOptions(List<decimal[]> scope, HashSet<decimal> selected, decimal tolerance)
        {
            // Retain selected targets even if only nearby readings exist in this scope.
            var choices = new SortedSet<decimal>(selected.Concat(scope.SelectMany(values => values)));
            var counts = choices.ToDictionary(value => value, _ => 0);
            foreach (var values in scope)
            {
                var matched = new HashSet<decimal>();
                foreach (decimal value in values)
                    matched.UnionWith(choices.GetViewBetween(Lower(value, tolerance), Upper(value, tolerance)));
                foreach (decimal value in matched) counts[value]++;
            }
            return choices.Select(value => new Option(FormatDecimal(value), counts[value], selected.Contains(value))).ToArray();
        }

        private static decimal Lower(decimal value, decimal tolerance) =>
            value < decimal.MinValue + tolerance ? decimal.MinValue : value - tolerance;

        private static decimal Upper(decimal value, decimal tolerance) =>
            value > decimal.MaxValue - tolerance ? decimal.MaxValue : value + tolerance;

        private static Entry ReadEntry(DataRow row)
        {
            string originalVector = Text(row, "vector_group");
            var legacy = LegacyVector.Match(originalVector ?? "");
            string prim = NormalizeWinding(Text(row, "vector_group_prim") ?? legacy.Groups["prim"].Value);
            string sec = ClockedWinding(row, "vector_group_sec", legacy, "sec");
            string tert = ClockedWinding(row, "vector_group_tertiary", legacy, "tert");
            bool hasTertiary = row.Field<bool>("has_tertiary") || tert != null || Text(row, "vector_group_tertiary") != null;
            var uk = (row.Field<string[]>("uk_values") ?? Array.Empty<string>()).Select(ParseDecimal).OfType<decimal>()
                .Distinct().OrderDescending().ToArray();
            if (uk.Length > 0) row["uk"] = string.Join(" / ", uk.Select(FormatDecimal));
            if (tert != null) row["vector_group"] = $"{prim ?? "-"} / {sec ?? "-"} / {tert}";
            else if (sec != null) row["vector_group"] = $"{prim ?? "-"} / {sec}";
            else if (prim != null) row["vector_group"] = prim;
            string serial = Text(row, "serial_no");
            row["serial_no"] = serial == null || serial.Contains("unknown", StringComparison.OrdinalIgnoreCase) ? "Unknown" : serial;
            return new Entry(row, new[] { Text(row, "ratio"), prim, sec, tert, Text(row, "tap_configuration") }, uk, hasTertiary);
        }

        private static string ClockedWinding(DataRow row, string column, Match legacy, string part)
        {
            string rawLegacyCode = legacy.Groups[part].Value;
            string legacyCode = NormalizeWinding(rawLegacyCode);
            string winding = NormalizeWinding(Text(row, column) ?? rawLegacyCode);
            if (winding == null) return null;

            int? number = row.IsNull(column + "_val") ? null : Convert.ToInt32(row[column + "_val"], CultureInfo.InvariantCulture);
            if (number is >= 0 and <= 11)
                return winding + number.Value.ToString(CultureInfo.InvariantCulture);
            string legacyClock = legacy.Groups[part + "Clock"].Value;
            return winding == legacyCode && legacyClock.Length > 0 ? winding + legacyClock : null;
        }

        private static string NormalizeWinding(string code) => code?.ToUpperInvariant() switch
        {
            "D" => "D",
            "Y" => "Y",
            "YN" => "Yn",
            "Z" => "Z",
            "ZN" => "Zn",
            _ => null
        };

        private static string Text(DataRow row, string column)
        {
            string value = row.Field<string>(column)?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static Dictionary<string, string[]> ReadSelections(string json)
        {
            if (string.IsNullOrEmpty(json)) return new Dictionary<string, string[]>();
            return JsonSerializer.Deserialize<Dictionary<string, string[]>>(json) ?? new Dictionary<string, string[]>();
        }

        private static string[] Values(Dictionary<string, string[]> input, string key) =>
            input.GetValueOrDefault(key) ?? Array.Empty<string>();

        private static decimal? ParseDecimal(string value) =>
            decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number) ? number : null;

        private static string FormatDecimal(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    }
}
