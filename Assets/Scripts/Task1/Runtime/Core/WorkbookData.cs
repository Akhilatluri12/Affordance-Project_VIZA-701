using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// One row of the team's data workbook ("Task1_PickAndPlace_Data_Workbook_v2.xlsx", sheet "Individual
    /// Measurements"): one row per experimental (non-practice) trial, columns A..AG in the workbook's order.
    /// Missing values are null and are written as blank cells, never 0.
    /// </summary>
    [Serializable]
    public class IndividualMeasurement
    {
        public long PID;                    // A  participant number (P7 -> 7)
        public int trials_num;              // B  1, 2, 3, ... in session order (experimental trials only)
        public int agent_condition;         // C  0 = agent off, 1 = agent on
        public string handedness;           // D  "left" | "right" (designated response hand)
        public string task_type;            // E  "pick_and_place"
        public int miss_num;                // F  grab misses (hand entered a mug's volume without grabbing it)
        public int retry_count;             // G  re-grabs of the target after letting go of it
        public double? initiation_time_sec; // H  cue -> hand leaves the start oval
        public double? execution_time_sec;  // I  movement onset -> grab
        public double? response_time_sec;   // J  H + I (= cue -> grab)   [formula in the workbook]
        public string target_mug;           // K  cued mug: Owned | Neutral | AgentOwned
        public string current_mug;          // L  mug actually grabbed (blank if none)
        public int wrong_pick_num;          // M  grabs of a non-cued mug
        public double? time_duration;       // N  cue -> end of trial (s)
        public Vector3? controller_p, controller_r;     // O..T  grab interactor (hand/controller) at release
        public Vector3? mug_p, mug_r;                   // U..Z  grabbed mug at the end of the trial (settled on success)
        public Vector3? destination_p, destination_r;   // AA..AF placement square
        public double? error_rate;          // AG horizontal (x,z) distance mug centre - square centre (m)  [formula]
        public string user_owned_mug;       // AH the participant's own mug (e.g. "blue mug with the birds"), every trial

        // Not workbook columns: kept in memory and written to participant_metadata.json ("trials"), not to the trial file.
        public string plannedTrialId = "", outcome = "";
        public bool valid;

        public static readonly string[] Header =
        {
            "PID", "trials_num", "agent_condition", "handedness", "task_type", "miss_num", "retry_count",
            "initiation_time_sec", "execution_time_sec", "response_time_sec", "target_mug", "current_mug", "wrong_pick_num",
            "time_duration", "controller_px", "controller_py", "controller_pz", "controller_rx", "controller_ry", "controller_rz",
            "mug_px", "mug_py", "mug_pz", "mug_rx", "mug_ry", "mug_rz",
            "destination_px", "destination_py", "destination_pz", "destination_rx", "destination_ry", "destination_rz", "error_rate",
            "user_owned_mug",
        };

        /// <summary>CSV export header: exactly the 34 workbook columns A..AH, so the rows paste into the workbook at row 2.</summary>
        public static string CsvHeader => Csv.Row(Header);

        public static IndividualMeasurement From(TrialRecord r, long pid, int trialNumber, StudyHand hand, string userOwnedMug = "")
        {
            var p = r.planned;
            var m = new IndividualMeasurement
            {
                PID = pid,
                trials_num = trialNumber,
                agent_condition = p.presence == PresenceCondition.AgentPresent ? 1 : 0,
                handedness = hand == StudyHand.Left ? "left" : "right",
                task_type = "pick_and_place",
                miss_num = r.MissCount,
                retry_count = r.retryCount,
                initiation_time_sec = r.InitiationTime,
                execution_time_sec = r.MovementTime,
                target_mug = p.targetOwner.ToString(),
                current_mug = r.GrabbedAfterCue ? r.contactOwner : "",
                wrong_pick_num = r.wrongPickCount,
                time_duration = r.Duration,
                controller_p = r.hasReleasePose ? r.releaseInteractorPos : (Vector3?)null,
                controller_r = r.hasReleasePose ? r.releaseInteractorEuler : (Vector3?)null,
                mug_p = r.hasMugPose ? r.mugPos : (Vector3?)null,
                mug_r = r.hasMugPose ? r.mugEuler : (Vector3?)null,
                destination_p = r.hasPadPose ? r.padPos : (Vector3?)null,
                destination_r = r.hasPadPose ? r.padEuler : (Vector3?)null,
                user_owned_mug = userOwnedMug ?? "",
                plannedTrialId = p.plannedTrialId,
                outcome = r.outcome.ToString(),
                valid = r.Valid,
            };
            m.ComputeDerived();
            return m;
        }

        /// <summary>The workbook's two formula columns, computed the same way (J = H + I; AG = horizontal distance).</summary>
        public void ComputeDerived()
        {
            response_time_sec = initiation_time_sec.HasValue && execution_time_sec.HasValue ? initiation_time_sec + execution_time_sec : null;
            error_rate = mug_p.HasValue && destination_p.HasValue
                ? Math.Sqrt(Sq(mug_p.Value.x - destination_p.Value.x) + Sq(mug_p.Value.z - destination_p.Value.z))
                : (double?)null;
        }

        static double Sq(double v) => v * v;

        /// <summary>Cell values A..AH: double, string or null (blank).</summary>
        public object[] Cells()
        {
            object V(Vector3? v, int i) => v.HasValue ? (object)(double)v.Value[i] : null;
            return new object[]
            {
                (double)PID, (double)trials_num, (double)agent_condition, handedness, task_type, (double)miss_num, (double)retry_count,
                initiation_time_sec, execution_time_sec, response_time_sec, target_mug, NullIfEmpty(current_mug), (double)wrong_pick_num,
                time_duration,
                V(controller_p, 0), V(controller_p, 1), V(controller_p, 2), V(controller_r, 0), V(controller_r, 1), V(controller_r, 2),
                V(mug_p, 0), V(mug_p, 1), V(mug_p, 2), V(mug_r, 0), V(mug_r, 1), V(mug_r, 2),
                V(destination_p, 0), V(destination_p, 1), V(destination_p, 2), V(destination_r, 0), V(destination_r, 1), V(destination_r, 2),
                error_rate, NullIfEmpty(user_owned_mug),
            };
        }

        static object NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        public string ToCsv()
        {
            return Csv.Row(Cells().Select(Format).ToArray());
        }

        public static string Format(object v) => v switch
        {
            null => "",
            double d => d.ToString("0.######", CultureInfo.InvariantCulture),
            string s => s,
            _ => Convert.ToString(v, CultureInfo.InvariantCulture),
        };

        /// <summary>
        /// Parses a row of individual_measurements.csv (used by the Editor's combine-sessions tool). With the file's
        /// header, columns are found by name, so files from older builds (33 workbook columns + 3 traceability columns,
        /// or 34 + 3) read correctly too. Without a header the current 34-column layout is assumed.
        /// </summary>
        public static IndividualMeasurement FromCsv(string line, IList<string> header = null)
        {
            var raw = Csv.Split(line);
            if (raw.Count < 33) return null;
            var names = header ?? (raw.Count == 36 ? Header.Take(33).Concat(new[] { "planned_trial_id", "outcome", "valid" }).ToArray()
                                 : raw.Count >= 37 ? Header.Concat(new[] { "planned_trial_id", "outcome", "valid" }).ToArray() : Header);
            string Get(string name) { int i = names.IndexOf(name); return i >= 0 && i < raw.Count ? raw[i] : ""; }
            var c = new List<string>();
            foreach (var h in Header) c.Add(Get(h));
            string planned = Get("planned_trial_id"), outcome = Get("outcome"), valid = Get("valid");
            double? D(int i) => double.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
            int I(int i) => (int)(D(i) ?? 0);
            Vector3? V(int i) => D(i).HasValue && D(i + 1).HasValue && D(i + 2).HasValue
                ? new Vector3((float)D(i).Value, (float)D(i + 1).Value, (float)D(i + 2).Value) : (Vector3?)null;
            var m = new IndividualMeasurement
            {
                PID = (long)(D(0) ?? 0), trials_num = I(1), agent_condition = I(2), handedness = c[3], task_type = c[4],
                miss_num = I(5), retry_count = I(6), initiation_time_sec = D(7), execution_time_sec = D(8),
                target_mug = c[10], current_mug = c[11], wrong_pick_num = I(12), time_duration = D(13),
                controller_p = V(14), controller_r = V(17), mug_p = V(20), mug_r = V(23), destination_p = V(26), destination_r = V(29),
                user_owned_mug = c[33],
                plannedTrialId = planned, outcome = outcome, valid = valid == "1",
            };
            m.ComputeDerived();
            return m;
        }
    }

    /// <summary>One row of the workbook's "Summary" sheet: one participant x agent condition.</summary>
    [Serializable]
    public class SummaryMeasurement
    {
        public long PID;
        public int agent_cond;
        public string handedness = "";
        public string task_type = "pick_and_place";
        public double? total_miss, mean_initiation, mean_execution, mean_RT, total_wrong_pick, total_duration;
        public int total_trials;
        public double? mean_error, sd_error;

        public static readonly string[] Header =
        {
            "PID", "agent_cond", "handedness", "task_type", "total_miss", "mean_initiation", "mean_execution", "mean_RT",
            "total_wrong_pick", "total_duration", "total_trials", "mean_error", "sd_error",
        };

        /// <summary>Cell values A..M (double, string or null).</summary>
        public object[] Cells() => new object[]
        {
            (double)PID, (double)agent_cond, NullIfEmpty(handedness), task_type, total_miss, mean_initiation, mean_execution, mean_RT,
            total_wrong_pick, total_duration, (double)total_trials, mean_error, sd_error,
        };

        static object NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        public string ToCsv() => Csv.Row(Cells().Select(IndividualMeasurement.Format).ToArray());

        /// <summary>
        /// Same rules as the workbook's Summary formulas: sums over the rows of this PID and condition; means and the
        /// sample SD ignore blank values; everything but total_trials is blank when there are no rows; the SD needs at
        /// least two values.
        /// </summary>
        public static SummaryMeasurement Compute(long pid, int agent, IEnumerable<IndividualMeasurement> all)
        {
            var rows = all.Where(r => r.PID == pid && r.agent_condition == agent).ToList();
            var s = new SummaryMeasurement { PID = pid, agent_cond = agent, total_trials = rows.Count };
            if (rows.Count == 0) { s.task_type = "pick_and_place"; return s; }
            s.handedness = rows[0].handedness;
            s.task_type = rows[0].task_type;
            s.total_miss = rows.Sum(r => r.miss_num);
            s.mean_initiation = Mean(rows.Select(r => r.initiation_time_sec));
            s.mean_execution = Mean(rows.Select(r => r.execution_time_sec));
            s.mean_RT = Mean(rows.Select(r => r.response_time_sec));
            s.total_wrong_pick = rows.Sum(r => r.wrong_pick_num);
            s.total_duration = rows.Sum(r => r.time_duration ?? 0);
            s.mean_error = Mean(rows.Select(r => r.error_rate));
            s.sd_error = SampleSd(rows.Select(r => r.error_rate));
            return s;
        }

        /// <summary>Summary rows for every participant x condition present in the data (agent 0 then 1 per PID).</summary>
        public static List<SummaryMeasurement> ComputeAll(IEnumerable<IndividualMeasurement> all)
        {
            var list = all.ToList();
            var keys = list.Select(r => r.PID).Distinct().OrderBy(p => p);
            var result = new List<SummaryMeasurement>();
            foreach (var pid in keys)
                foreach (int agent in new[] { 0, 1 })
                    if (list.Any(r => r.PID == pid && r.agent_condition == agent)) result.Add(Compute(pid, agent, list));
            return result;
        }

        public static double? Mean(IEnumerable<double?> values)
        {
            var v = values.Where(x => x.HasValue).Select(x => x.Value).ToList();
            return v.Count == 0 ? (double?)null : v.Average();
        }

        public static double? SampleSd(IEnumerable<double?> values)
        {
            var v = values.Where(x => x.HasValue).Select(x => x.Value).ToList();
            if (v.Count < 2) return null;
            double mean = v.Average();
            return Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1));
        }

        public static string ToCsv(IEnumerable<SummaryMeasurement> rows)
        {
            var sb = new StringBuilder();
            sb.Append(Csv.Row(Header)).Append('\n');
            foreach (var r in rows) sb.Append(r.ToCsv()).Append('\n');
            return sb.ToString();
        }
    }
}
