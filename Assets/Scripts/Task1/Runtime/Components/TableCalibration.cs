using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace XRStudy.Task1
{
    [Serializable]
    public class TableCalibrationData
    {
        public Vector3 position;   // centre of the table's near edge, on the table surface (tracking/world space)
        public float yaw_deg;      // direction across the table, yaw only
        public string method;      // "Fingertip" | "PlaneDetection" | "Controller"
        public float edgeSpan_m;   // fingertip: distance between the two edge touches
        public float heightDiff_m; // fingertip: height difference between the two edge touches
        public string savedUtc;
        public float heightNudge_m;
        public float depth_m;      // near edge -> far edge of the real table (0 = use the protocol's realTableDepth_m)
        public float spaceBehind_m; // measured floor space behind the far edge to the wall/furniture (0 = not entered)
    }

    /// <summary>
    /// The table origin: centre of the near edge, on the table surface, +z pointing across the table.
    /// Every study object is a child of this transform. Saved to persistentDataPath so it survives restarts;
    /// can be redone at any time.
    /// </summary>
    public class TableCalibration : MonoBehaviour
    {
        const string FileName = "table_calibration.json";

        public bool HasCalibration { get; private set; }
        public TableCalibrationData Data { get; private set; }
        public Pose TablePose => new Pose(transform.position, transform.rotation);
        public event Action<TableCalibrationData> Changed;

        public static string SavePath => Path.Combine(Application.persistentDataPath, FileName);

        /// <summary>Controller lying on the table at the centre of the near edge, pointing across the table.</summary>
        public static TableCalibrationData FromController(Pose controller, float controllerOnTableHeight)
        {
            Vector3 fwd = controller.rotation * Vector3.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            return new TableCalibrationData
            {
                position = controller.position - Vector3.up * controllerOnTableHeight,
                yaw_deg = Quaternion.LookRotation(fwd.normalized, Vector3.up).eulerAngles.y,
                method = "Controller",
            };
        }

        /// <summary>
        /// Two fingertip touches on the table's near edge (participant's left, then right). Origin = midpoint on the
        /// table surface; +z = perpendicular to the edge, pointing away from the participant; height = mean of the two
        /// touches minus the fingertip joint's height above the surface.
        /// </summary>
        public static TableCalibrationData FromEdgeTouches(Vector3 left, Vector3 right, float fingertipHeight)
        {
            Vector3 edge = right - left; edge.y = 0f;
            if (edge.sqrMagnitude < 1e-6f) edge = Vector3.right;
            Vector3 across = Vector3.Cross(edge.normalized, Vector3.up);   // right x up = forward (away from the participant)
            Vector3 mid = (left + right) * 0.5f;
            return new TableCalibrationData
            {
                position = new Vector3(mid.x, mid.y - fingertipHeight, mid.z),
                yaw_deg = Quaternion.LookRotation(across, Vector3.up).eulerAngles.y,
                method = "Fingertip",
                edgeSpan_m = edge.magnitude,
                heightDiff_m = Mathf.Abs(left.y - right.y),
            };
        }

        public void Apply(TableCalibrationData data, bool save)
        {
            Data = data;
            HasCalibration = true;
            transform.SetPositionAndRotation(data.position + Vector3.up * data.heightNudge_m, Quaternion.Euler(0f, data.yaw_deg, 0f));
            if (save) Save();
            Changed?.Invoke(data);
        }

        /// <summary>Preview without saving (used while the experimenter is positioning the controller).</summary>
        public void Preview(TableCalibrationData data) =>
            transform.SetPositionAndRotation(data.position + Vector3.up * data.heightNudge_m, Quaternion.Euler(0f, data.yaw_deg, 0f));

        /// <summary>Moves the table so its surface is at this world height (keeps position in x/z and yaw).</summary>
        public void SetSurfaceHeight(float worldY)
        {
            if (Data == null) return;
            Data.heightNudge_m = worldY - Data.position.y;
            Apply(Data, true);
        }

        /// <summary>
        /// Stillness detector for fingertip captures: adds a sample, and returns true with the mean position once the
        /// samples cover <paramref name="hold"/> seconds within <paramref name="radius"/>.
        /// </summary>
        public static bool IsStill(List<(float t, Vector3 p)> samples, float now, Vector3 point, float radius, float hold, out Vector3 mean)
        {
            samples.Add((now, point));
            while (samples.Count > 0 && now - samples[0].t > hold + 0.05f) samples.RemoveAt(0);
            mean = Vector3.zero;
            foreach (var x in samples) mean += x.p;
            mean /= Mathf.Max(1, samples.Count);
            foreach (var x in samples)
                if (Vector3.Distance(x.p, mean) > radius) { samples.RemoveRange(0, samples.Count - 1); return false; }
            return samples.Count > 5 && now - samples[0].t >= hold;
        }

        /// <summary>Sets the real table's depth (near edge to far edge); the agent sits just behind the far edge.</summary>
        public void SetDepth(float depth)
        {
            if (Data == null) return;
            Data.depth_m = Mathf.Clamp(depth, 0.3f, 2f);
            Apply(Data, true);
        }

        /// <summary>Measured space behind the table's far edge (for the agent's chair), saved with the calibration.</summary>
        public void SetSpaceBehind(float space)
        {
            if (Data == null) return;
            Data.spaceBehind_m = Mathf.Clamp(space, 0f, 3f);
            Apply(Data, true);
        }

        public void NudgeHeight(float delta)
        {
            if (Data == null) return;
            Data.heightNudge_m += delta;
            Apply(Data, true);
        }

        public void Save()
        {
            try
            {
                Data.savedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                File.WriteAllText(SavePath, JsonUtility.ToJson(Data, true));
            }
            catch (Exception e) { Debug.LogWarning("[Task1] Could not save calibration: " + e.Message); }
        }

        public static TableCalibrationData Load()
        {
            try { return File.Exists(SavePath) ? JsonUtility.FromJson<TableCalibrationData>(File.ReadAllText(SavePath)) : null; }
            catch (Exception e) { Debug.LogWarning("[Task1] Could not read calibration: " + e.Message); return null; }
        }
    }
}
