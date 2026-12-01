using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRStudy.Task1.Tests
{
    public class DataWorkbookTests
    {
        static readonly XNamespace k_Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string TemplatePath = "Assets/Scripts/Task1/Resources/Task1_PickAndPlace_Data_Workbook_v2.bytes";

        static IndividualMeasurement Row(long pid, int n, int agent, double? init, double? exec, Vector3? mug, int miss = 0, int wrong = 0)
        {
            var m = new IndividualMeasurement
            {
                PID = pid, trials_num = n, agent_condition = agent, handedness = "right", task_type = "pick_and_place",
                miss_num = miss, wrong_pick_num = wrong, initiation_time_sec = init, execution_time_sec = exec,
                target_mug = "Owned", current_mug = "Owned", time_duration = 2.0,
                mug_p = mug, mug_r = mug.HasValue ? Vector3.zero : (Vector3?)null,
                destination_p = new Vector3(0f, 0f, 0.2f), destination_r = Vector3.zero,
                user_owned_mug = "blue mug with the birds",
            };
            m.ComputeDerived();
            return m;
        }

        [Test] // Workbook columns and formula columns computed like the workbook (J = H + I, AG = horizontal distance)
        public void IndividualRowMatchesWorkbook()
        {
            Assert.AreEqual(34, IndividualMeasurement.Header.Length);
            Assert.AreEqual("error_rate", IndividualMeasurement.Header[32]);
            Assert.AreEqual("user_owned_mug", IndividualMeasurement.Header[33]);
            var r = Row(7, 1, 1, 0.3, 0.5, new Vector3(0.03f, 0.01f, 0.24f));
            Assert.AreEqual(0.8, r.response_time_sec.Value, 1e-9);
            Assert.AreEqual(0.05, r.error_rate.Value, 1e-6);
            Assert.IsNull(Row(7, 2, 1, 0.3, null, null).response_time_sec, "blank when a part is missing");
            Assert.IsNull(Row(7, 2, 1, 0.3, null, null).error_rate);
            var back = IndividualMeasurement.FromCsv(r.ToCsv());
            Assert.AreEqual(r.ToCsv(), back.ToCsv(), "CSV round trip");
            Assert.AreEqual("blue mug with the birds", back.user_owned_mug);
            // The trial file is exactly the 34 workbook columns (no traceability columns).
            Assert.AreEqual(34, Csv.Split(r.ToCsv()).Count);
            Assert.AreEqual(string.Join(",", IndividualMeasurement.Header), IndividualMeasurement.CsvHeader);
            // Files from earlier builds read correctly by header: 33 workbook columns + 3 traceability, and 34 + 3.
            var cells = Csv.Split(r.ToCsv());
            var trace = new[] { "B1-T01", "Success", "1" };
            var h37 = IndividualMeasurement.Header.Concat(new[] { "planned_trial_id", "outcome", "valid" }).ToList();
            var v37 = IndividualMeasurement.FromCsv(Csv.Row(cells.Concat(trace).ToArray()), h37);
            Assert.AreEqual(r.ToCsv(), v37.ToCsv());
            Assert.AreEqual("B1-T01", v37.plannedTrialId);
            var h36 = IndividualMeasurement.Header.Take(33).Concat(new[] { "planned_trial_id", "outcome", "valid" }).ToList();
            var v36 = IndividualMeasurement.FromCsv(Csv.Row(cells.Take(33).Concat(trace).ToArray()), h36);
            Assert.AreEqual("", v36.user_owned_mug);
            Assert.AreEqual("Success", v36.outcome);
            Assert.AreEqual(r.ToCsv().Replace(",blue mug with the birds", ","), v36.ToCsv());
        }

        [Test] // Summary: sums, means ignoring blanks, sample SD (blank below 2 values), all blank without rows
        public void SummaryFollowsWorkbookRules()
        {
            var rows = new List<IndividualMeasurement>
            {
                Row(3, 1, 0, 0.2, 0.4, new Vector3(0f, 0f, 0.21f), miss: 1),
                Row(3, 2, 0, 0.4, 0.6, new Vector3(0f, 0f, 0.23f), wrong: 1),
                Row(3, 3, 0, null, null, null),
                Row(3, 4, 1, 0.3, 0.3, new Vector3(0f, 0f, 0.2f)),
            };
            var s = SummaryMeasurement.Compute(3, 0, rows);
            Assert.AreEqual(3, s.total_trials);
            Assert.AreEqual(1, s.total_miss);
            Assert.AreEqual(1, s.total_wrong_pick);
            Assert.AreEqual(0.3, s.mean_initiation.Value, 1e-9);
            Assert.AreEqual(0.8, s.mean_RT.Value, 1e-9);
            Assert.AreEqual(6.0, s.total_duration.Value, 1e-9);
            Assert.AreEqual(0.02, s.mean_error.Value, 1e-6);
            Assert.AreEqual(System.Math.Sqrt(2) * 0.01, s.sd_error.Value, 1e-6);
            Assert.IsNull(SummaryMeasurement.Compute(3, 1, rows).sd_error, "one value -> no SD");
            var none = SummaryMeasurement.Compute(9, 0, rows);
            Assert.AreEqual(0, none.total_trials);
            Assert.IsNull(none.total_miss);
            Assert.AreEqual(2, SummaryMeasurement.ComputeAll(rows).Count);
        }

        static Dictionary<string, XElement> Cells(byte[] xlsx, string sheetFile)
        {
            using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
            using var s = zip.GetEntry(sheetFile).Open();
            return XDocument.Load(s).Descendants(k_Main + "c").ToDictionary(c => (string)c.Attribute("r"));
        }

        static string V(Dictionary<string, XElement> cells, string r) =>
            cells.TryGetValue(r, out var c) ? (string)c.Element(k_Main + "v") ?? (string)c.Element(k_Main + "is")?.Element(k_Main + "t") ?? "" : null;

        [Test] // Fills the real template: values in Individual Measurements, formulas kept, Summary results cached
        public void FillsTheTeamTemplate()
        {
            var template = File.ReadAllBytes(TemplatePath);
            var rows = new List<IndividualMeasurement>();
            for (int i = 1; i <= 24; i++) rows.Add(Row(2, i, i > 12 ? 1 : 0, 0.3, 0.5, new Vector3(0.01f * (i % 3), 0f, 0.2f)));
            var xlsx = XlsxWorkbookFiller.Fill(template, rows);

            var ind = Cells(xlsx, "xl/worksheets/sheet1.xml");
            Assert.AreEqual("PID", V(ind, "A1"));
            Assert.AreEqual("2", V(ind, "A2"));
            Assert.AreEqual("right", V(ind, "D2"));
            Assert.AreEqual("pick_and_place", V(ind, "E2"));
            Assert.IsNotNull(ind["J2"].Element(k_Main + "f"), "response_time_sec keeps its formula");
            Assert.AreEqual(0.8, double.Parse(V(ind, "J2"), System.Globalization.CultureInfo.InvariantCulture), 1e-9);
            Assert.IsNotNull(ind["AG25"].Element(k_Main + "f"), "error_rate keeps its formula");
            Assert.AreEqual("", V(ind, "A26"), "untouched rows stay empty");
            Assert.AreEqual("user_owned_mug", V(ind, "AH1"));
            Assert.AreEqual("blue mug with the birds", V(ind, "AH2"));
            Assert.AreEqual("blue mug with the birds", V(ind, "AH25"));

            var sum = Cells(xlsx, "xl/worksheets/sheet2.xml");
            // Template rows: PID 1 agent 0/1 in rows 2-3, PID 2 in rows 4-5.
            Assert.AreEqual("2", V(sum, "A4"));
            Assert.AreEqual("right", V(sum, "C4"));
            Assert.AreEqual("12", V(sum, "K4"));
            Assert.AreEqual("12", V(sum, "K5"));
            Assert.AreEqual(0.8, double.Parse(V(sum, "H4"), System.Globalization.CultureInfo.InvariantCulture), 1e-9);
            Assert.AreEqual("0", V(sum, "K2"), "participants without data count 0 trials");
            Assert.IsNotNull(sum["M4"].Element(k_Main + "f"), "SD keeps its array formula");
        }

        [Test] // More than 720 rows / participants above 30: rows and Summary keys are added with the same formulas
        public void ExtendsBeyondTemplate()
        {
            var template = File.ReadAllBytes(TemplatePath);
            var rows = new List<IndividualMeasurement>();
            for (long p = 1; p <= 31; p++)
                for (int i = 1; i <= 24; i++) rows.Add(Row(p, i, i > 12 ? 1 : 0, 0.2, 0.2, new Vector3(0f, 0f, 0.2f)));
            var xlsx = XlsxWorkbookFiller.Fill(template, rows);
            var ind = Cells(xlsx, "xl/worksheets/sheet1.xml");
            Assert.AreEqual("31", V(ind, "A745"));
            Assert.AreEqual("IF(COUNT(H745,I745)=2,H745+I745,\"\")", (string)ind["J745"].Element(k_Main + "f"));
            var sum = Cells(xlsx, "xl/worksheets/sheet2.xml");
            Assert.AreEqual("31", V(sum, "A62"));
            Assert.AreEqual("1", V(sum, "B63"));
            Assert.AreEqual("12", V(sum, "K63"));
            StringAssert.Contains("$A62", (string)sum["E62"].Element(k_Main + "f"));
            StringAssert.Contains("$745", (string)sum["E62"].Element(k_Main + "f"), "ranges grow to cover all rows");
            Assert.AreEqual("M63", (string)sum["M63"].Element(k_Main + "f").Attribute("ref"));
        }
    }
}
