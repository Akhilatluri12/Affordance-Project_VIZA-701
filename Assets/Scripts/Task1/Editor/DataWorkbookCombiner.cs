using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace XRStudy.Task1.Editor
{
    /// <summary>
    /// Builds the team's master data workbook from sessions copied off the headset
    /// (adb pull .../files/Task1Sessions/). Reads every session's individual_measurements.csv, fills
    /// "Individual Measurements" in the template (Task1_PickAndPlace_Data_Workbook_v2) and lets the workbook's
    /// Summary formulas summarize them; the summaries are also cached so they show without recalculation.
    /// If a participant has several sessions (e.g. a restarted pilot), only the most recent one is used.
    /// Menu: XR Study > Task 1 > Combine Sessions Into Data Workbook...
    /// </summary>
    public static class DataWorkbookCombiner
    {
        const string TemplateAsset = "Assets/Scripts/Task1/Resources/Task1_PickAndPlace_Data_Workbook_v2.bytes";

        [MenuItem("XR Study/Task 1/Combine Sessions Into Data Workbook...")]
        static void Menu()
        {
            string folder = EditorUtility.OpenFolderPanel("Folder with the pulled Task1Sessions", "", "");
            if (string.IsNullOrEmpty(folder)) return;
            string output = EditorUtility.SaveFilePanel("Save the filled data workbook", folder, "Task1_PickAndPlace_Data_Workbook_filled", "xlsx");
            if (string.IsNullOrEmpty(output)) return;
            var report = Combine(folder, output);
            Debug.Log("[Task1] " + report);
            EditorUtility.DisplayDialog("Data workbook", report, "OK");
        }

        /// <summary>
        /// Batch mode: Unity -batchmode -quit -projectPath &lt;project&gt; -executeMethod
        /// XRStudy.Task1.Editor.DataWorkbookCombiner.CombineFromCommandLine -sessions &lt;folder&gt; -output &lt;file.xlsx&gt;
        /// </summary>
        public static void CombineFromCommandLine()
        {
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string name) { int i = System.Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            string sessions = Arg("-sessions"), output = Arg("-output");
            if (sessions == null || output == null) { Debug.LogError("[Task1] Usage: -sessions <folder> -output <file.xlsx>"); EditorApplication.Exit(2); return; }
            Debug.Log("[Task1] " + Combine(sessions, output));
        }

        /// <summary>Combines every session under <paramref name="sessionsFolder"/> into <paramref name="outputPath"/>.</summary>
        public static string Combine(string sessionsFolder, string outputPath)
        {
            var files = Directory.GetFiles(sessionsFolder, "individual_measurements.csv", SearchOption.AllDirectories);
            // Latest session per participant (session folders are named Task1_P<id>_<UTC timestamp>, so names sort by time).
            var latest = new Dictionary<long, (string dir, List<IndividualMeasurement> rows)>();
            var skipped = new List<string>();
            foreach (var f in files.OrderBy(Path.GetDirectoryName))
            {
                var lines = File.ReadAllLines(f);
                if (lines.Length == 0) continue;
                var header = Csv.Split(lines[0]);
                var rows = lines.Skip(1).Where(l => l.Trim().Length > 0)
                    .Select(l => IndividualMeasurement.FromCsv(l, header)).Where(r => r != null).ToList();
                if (rows.Count == 0) { skipped.Add(Path.GetFileName(Path.GetDirectoryName(f)) + " (no trials)"); continue; }
                long pid = rows[0].PID;
                if (latest.TryGetValue(pid, out var prev)) skipped.Add(Path.GetFileName(prev.dir) + $" (older session of P{pid})");
                latest[pid] = (Path.GetDirectoryName(f), rows);
            }
            var all = latest.Values.SelectMany(v => v.rows).ToList();
            var template = File.ReadAllBytes(TemplateAsset);
            File.WriteAllBytes(outputPath, XlsxWorkbookFiller.Fill(template, all));
            return $"Data workbook written: {outputPath}\n{latest.Count} participant(s), {all.Count} trial rows." +
                   (skipped.Count > 0 ? "\nNot used: " + string.Join(", ", skipped) : "");
        }
    }
}
