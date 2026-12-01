using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XRStudy.Task1
{
    /// <summary>
    /// Fills the team's data workbook template (Task1_PickAndPlace_Data_Workbook_v2.xlsx) without changing its
    /// layout: values go into the existing cells of "Individual Measurements" (rows 2..), keeping every style,
    /// comment, validation and formula. The workbook's formula cells (response_time_sec, error_rate and the whole
    /// "Summary" sheet) keep their formulas and also get the computed results as cached values, so the numbers show
    /// in any viewer; Excel recalculates on open (fullCalcOnLoad). Rows / Summary keys beyond the template's 720 rows
    /// and 30 participants are added with the same formulas.
    /// </summary>
    public static class XlsxWorkbookFiller
    {
        public const string IndividualSheet = "Individual Measurements";
        public const string SummarySheet = "Summary";
        const int TemplateLastRow = 721;
        static readonly XNamespace k_Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static readonly XNamespace k_Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static readonly XNamespace k_PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        static readonly CultureInfo k_Inv = CultureInfo.InvariantCulture;

        public static byte[] Fill(byte[] template, IList<IndividualMeasurement> rows)
        {
            using var input = new ZipArchive(new MemoryStream(template), ZipArchiveMode.Read);
            var sheets = SheetPaths(input);
            if (!sheets.TryGetValue(IndividualSheet, out var individualPath) || !sheets.TryGetValue(SummarySheet, out var summaryPath))
                throw new InvalidDataException("Template must contain the sheets 'Individual Measurements' and 'Summary'.");

            var ordered = rows.OrderBy(r => r.PID).ThenBy(r => r.trials_num).ToList();
            int lastDataRow = Math.Max(TemplateLastRow, ordered.Count + 1);

            var output = new MemoryStream();
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                foreach (var entry in input.Entries)
                {
                    var outEntry = zip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                    using var dst = outEntry.Open();
                    if (entry.FullName == individualPath || entry.FullName == summaryPath)
                    {
                        XDocument doc;
                        using (var src = entry.Open()) doc = XDocument.Load(src);
                        if (entry.FullName == individualPath) FillIndividual(doc, ordered, lastDataRow);
                        else FillSummary(doc, ordered, lastDataRow);
                        using var w = new StreamWriter(dst, new UTF8Encoding(false));
                        doc.Save(w, SaveOptions.DisableFormatting);
                    }
                    else
                    {
                        using var src = entry.Open();
                        src.CopyTo(dst);
                    }
                }
            }
            return output.ToArray();
        }

        // ------------------------------------------------------------------ Individual Measurements

        static void FillIndividual(XDocument doc, List<IndividualMeasurement> rows, int lastDataRow)
        {
            var sheetData = doc.Root.Element(k_Main + "sheetData");
            var rowMap = sheetData.Elements(k_Main + "row").ToDictionary(r => (int)r.Attribute("r"));
            var templateRow = rowMap.TryGetValue(2, out var t2) ? t2 : null;
            // Headers missing from an older template (e.g. user_owned_mug) are added in the header style.
            if (rowMap.TryGetValue(1, out var headerRow))
            {
                var style = headerRow.Elements(k_Main + "c").Select(c => (string)c.Attribute("s")).FirstOrDefault(x => x != null);
                for (int c = 0; c < IndividualMeasurement.Header.Length; c++)
                {
                    string reference = ColumnName(c) + "1";
                    if (headerRow.Elements(k_Main + "c").Any(x => (string)x.Attribute("r") == reference)) continue;
                    SetCell(headerRow, reference, IndividualMeasurement.Header[c]);
                    if (style != null) headerRow.Elements(k_Main + "c").First(x => (string)x.Attribute("r") == reference).SetAttributeValue("s", style);
                }
            }
            for (int i = 0; i < rows.Count; i++)
            {
                int r = i + 2;
                if (!rowMap.TryGetValue(r, out var rowEl))
                {
                    rowEl = CloneRow(templateRow, 2, r, RelativeRowRefs);
                    sheetData.Add(rowEl);
                    rowMap[r] = rowEl;
                }
                var cells = rows[i].Cells();
                for (int c = 0; c < cells.Length; c++) SetCell(rowEl, ColumnName(c) + r, cells[c]);
            }
            SetDimension(doc, "A1:" + ColumnName(IndividualMeasurement.Header.Length - 1) + lastDataRow);
        }

        // ------------------------------------------------------------------ Summary

        static void FillSummary(XDocument doc, List<IndividualMeasurement> rows, int lastDataRow)
        {
            var sheetData = doc.Root.Element(k_Main + "sheetData");
            var rowEls = sheetData.Elements(k_Main + "row").ToList();
            var templateRow = rowEls.FirstOrDefault(r => (int)r.Attribute("r") == 2);

            // Keys already in the sheet (PID, agent_cond) -> row element.
            var keyed = new Dictionary<(long, int), XElement>();
            foreach (var rowEl in rowEls)
            {
                int r = (int)rowEl.Attribute("r");
                if (r < 2) continue;
                var a = NumberAt(rowEl, "A" + r); var b = NumberAt(rowEl, "B" + r);
                if (a.HasValue && b.HasValue) keyed[((long)a.Value, (int)b.Value)] = rowEl;
            }
            // Every participant in the data gets both agent rows, like the template (PID 1..30 x 0/1).
            int nextRow = rowEls.Count == 0 ? 2 : rowEls.Max(r => (int)r.Attribute("r")) + 1;
            foreach (var pid in rows.Select(x => x.PID).Distinct().OrderBy(p => p))
                foreach (int agent in new[] { 0, 1 })
                {
                    if (keyed.ContainsKey((pid, agent)) || templateRow == null) continue;
                    var el = CloneRow(templateRow, 2, nextRow, SummaryRowRefs);
                    SetCell(el, "A" + nextRow, (double)pid);
                    SetCell(el, "B" + nextRow, (double)agent);
                    sheetData.Add(el);
                    keyed[(pid, agent)] = el;
                    nextRow++;
                }

            foreach (var kv in keyed)
            {
                var el = kv.Value;
                int r = (int)el.Attribute("r");
                if (lastDataRow != TemplateLastRow)
                    foreach (var f in el.Descendants(k_Main + "f"))
                        f.Value = f.Value.Replace("$" + TemplateLastRow, "$" + lastDataRow);
                var s = SummaryMeasurement.Compute(kv.Key.Item1, kv.Key.Item2, rows);
                var cells = s.Cells();
                for (int c = 2; c < cells.Length; c++)
                {
                    if (c == 3) continue;   // task_type is a typed constant in the template
                    object v = cells[c];
                    if (c == 2 && v == null) v = "";                       // handedness: INDEX(...)&"" yields ""
                    SetCell(el, ColumnName(c) + r, v);
                }
            }
            int maxRow = sheetData.Elements(k_Main + "row").Select(x => (int)x.Attribute("r")).DefaultIfEmpty(1).Max();
            SetDimension(doc, "A1:" + ColumnName(SummaryMeasurement.Header.Length - 1) + maxRow);
        }

        // ------------------------------------------------------------------ cells

        /// <summary>
        /// Writes a value. Formula cells keep their formula and get the value as the cached result
        /// (null -> the formula's "" result). Other cells: number, inline string, or empty (null).
        /// </summary>
        static void SetCell(XElement rowEl, string reference, object value)
        {
            var cell = rowEl.Elements(k_Main + "c").FirstOrDefault(c => (string)c.Attribute("r") == reference);
            if (cell == null)
            {
                cell = new XElement(k_Main + "c", new XAttribute("r", reference));
                int col = ColumnIndex(reference);
                var after = rowEl.Elements(k_Main + "c").LastOrDefault(c => ColumnIndex((string)c.Attribute("r")) < col);
                if (after != null) after.AddAfterSelf(cell); else rowEl.AddFirst(cell);
            }
            var formula = cell.Element(k_Main + "f");
            if (formula != null)
            {
                cell.Elements().Where(e => e.Name != k_Main + "f").Remove();
                if (value is double d) { cell.SetAttributeValue("t", null); cell.Add(new XElement(k_Main + "v", Num(d))); }
                else { cell.SetAttributeValue("t", "str"); cell.Add(new XElement(k_Main + "v", value as string ?? "")); }
                return;
            }
            cell.RemoveNodes();
            switch (value)
            {
                case null:
                    cell.SetAttributeValue("t", "n");
                    break;
                case double d:
                    cell.SetAttributeValue("t", "n");
                    cell.Add(new XElement(k_Main + "v", Num(d)));
                    break;
                default:
                    cell.SetAttributeValue("t", "inlineStr");
                    cell.Add(new XElement(k_Main + "is", new XElement(k_Main + "t", Convert.ToString(value, k_Inv))));
                    break;
            }
        }

        static string Num(double d) => d.ToString("R", k_Inv);

        static double? NumberAt(XElement rowEl, string reference)
        {
            var v = rowEl.Elements(k_Main + "c").FirstOrDefault(c => (string)c.Attribute("r") == reference)?.Element(k_Main + "v");
            return v != null && double.TryParse(v.Value, NumberStyles.Float, k_Inv, out var d) ? d : (double?)null;
        }

        /// <summary>Copies a row, renumbering its cells and the formulas' row-relative references.</summary>
        static XElement CloneRow(XElement source, int fromRow, int toRow, Func<string, int, int, string> fixFormula)
        {
            var el = new XElement(source);
            el.SetAttributeValue("r", toRow);
            foreach (var c in el.Elements(k_Main + "c"))
            {
                string col = Regex.Match((string)c.Attribute("r"), "^[A-Z]+").Value;
                c.SetAttributeValue("r", col + toRow);
                var f = c.Element(k_Main + "f");
                if (f != null)
                {
                    f.Value = fixFormula(f.Value, fromRow, toRow);
                    if (f.Attribute("ref") != null) f.SetAttributeValue("ref", col + toRow);
                    c.Elements(k_Main + "v").Remove();
                }
                else if (c.Attribute("t")?.Value != "inlineStr") { c.RemoveNodes(); }
            }
            return el;
        }

        /// <summary>Individual sheet: H2, AA2, ... (relative refs) -> same columns in the new row.</summary>
        static string RelativeRowRefs(string formula, int from, int to) =>
            Regex.Replace(formula, $"(?<=[A-Z]){from}(?!\\d)", to.ToString(k_Inv));

        /// <summary>Summary sheet: only $A2 / $B2 are row-relative; the data ranges are absolute.</summary>
        static string SummaryRowRefs(string formula, int from, int to) =>
            Regex.Replace(formula, $"\\$([AB]){from}(?!\\d)", m => "$" + m.Groups[1].Value + to.ToString(k_Inv));

        static void SetDimension(XDocument doc, string reference)
        {
            var dim = doc.Root.Element(k_Main + "dimension");
            if (dim != null) dim.SetAttributeValue("ref", reference);
        }

        public static string ColumnName(int index)
        {
            string s = "";
            for (int n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
            return s;
        }

        static int ColumnIndex(string reference)
        {
            int n = 0;
            foreach (char ch in reference) { if (ch < 'A' || ch > 'Z') break; n = n * 26 + (ch - 'A' + 1); }
            return n - 1;
        }

        /// <summary>Sheet name -> zip entry path, from xl/workbook.xml and its relationships.</summary>
        static Dictionary<string, string> SheetPaths(ZipArchive zip)
        {
            XDocument Load(string name) { using var s = zip.GetEntry(name).Open(); return XDocument.Load(s); }
            var wb = Load("xl/workbook.xml");
            var rels = Load("xl/_rels/workbook.xml.rels").Root.Elements(k_PkgRel + "Relationship")
                .ToDictionary(r => (string)r.Attribute("Id"), r => (string)r.Attribute("Target"));
            var result = new Dictionary<string, string>();
            foreach (var s in wb.Root.Element(k_Main + "sheets").Elements(k_Main + "sheet"))
            {
                if (!rels.TryGetValue((string)s.Attribute(k_Rel + "id"), out var target)) continue;
                result[(string)s.Attribute("name")] = target.StartsWith("/") ? target.Substring(1) : "xl/" + target;
            }
            return result;
        }
    }
}
