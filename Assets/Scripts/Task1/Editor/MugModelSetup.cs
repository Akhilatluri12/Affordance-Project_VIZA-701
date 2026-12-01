using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace XRStudy.Task1.Editor
{
    /// <summary>
    /// Turns the VR-Affordance mug models into normalized prefabs that match the study's standard mug:
    /// 8 cm body diameter (= the shared contact/collider volume), base on the pivot, body centred on the pivot axis, handle toward local +x (the plain mug's
    /// handle direction). Assigns them to the protocol's ownership visuals if none are set.
    /// Menu: XR Study > Task 1 > Set Up Mug Models (also run by Build Study Scene).
    /// </summary>
    public static class MugModelSetup
    {
        public const string SourceDir = "Assets/ThirdParty/VRAffordanceMugs";
        public const string PrefabDir = "Assets/Prefabs/Task1/MugModels";
        const float TargetDiameter = 0.08f;   // = StudyMug body (contact/collider) diameter
        const float MaxHeight = 0.11f;

        /// <summary>Owner → model file (by colour, matching the slides: P1 blue, N green, NPC red). The participant's
        /// bird mug is the team's own model (bird_mug_handle.glb); the other two come from VR-Affordance.</summary>
        static readonly Dictionary<Owner, string> k_Default = new Dictionary<Owner, string>
        {
            { Owner.Owned, "bird_mug_handle" }, { Owner.Neutral, "flower_mug_g" }, { Owner.AgentOwned, "colorful_mug" },
        };

        [MenuItem("XR Study/Task 1/Set Up Mug Models")]
        static void Menu() => Debug.Log(Setup(AssetDatabase.LoadAssetAtPath<ProtocolConfig>(Task1SceneBuilder.ConfigPath)));

        public static string Setup(ProtocolConfig cfg)
        {
            if (!AssetDatabase.IsValidFolder(SourceDir)) return "No mug models at " + SourceDir;
            if (!AssetDatabase.IsValidFolder(PrefabDir)) AssetDatabase.CreateFolder("Assets/Prefabs/Task1", "MugModels");
            var made = new Dictionary<string, GameObject>();
            var report = new List<string>();
            foreach (var name in k_Default.Values)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{SourceDir}/{name}.glb");
                if (!src) { report.Add(name + " missing"); continue; }
                made[name] = BuildPrefab(src, name, out string info);
                report.Add(info);
            }
            if (cfg)
            {
                foreach (var kv in k_Default)
                {
                    var v = cfg.ownershipVisuals.Find(x => x.owner == kv.Key);
                    // Always (re)assign, so replacing a model file here updates the protocol too.
                    if (v != null && made.TryGetValue(kv.Value, out var p)) v.model = p;
                    if (v != null && string.IsNullOrEmpty(v.displayName))
                        v.displayName = kv.Key == Owner.Owned ? "blue mug with the birds" : kv.Key == Owner.Neutral ? "flowered mug" : "striped red and blue mug";
                }
                EditorUtility.SetDirty(cfg);
            }
            AssetDatabase.SaveAssets();
            return "Mug models: " + string.Join("; ", report);
        }

        static GameObject BuildPrefab(GameObject src, string name, out string info)
        {
            var root = new GameObject(name);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
            model.transform.SetParent(root.transform, false);

            // Gather the model's vertices in root space.
            var pts = new List<Vector3>();
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>())
                foreach (var v in mf.sharedMesh.vertices) pts.Add(root.transform.InverseTransformPoint(mf.transform.TransformPoint(v)));
            float minY = pts.Min(p => p.y), maxY = pts.Max(p => p.y);

            // Body axis = centre of the bounding box of the bottom slice (a clean circle; the handle attaches higher up).
            float h = maxY - minY;
            var bottom = pts.Where(p => p.y <= minY + h * 0.08f).ToList();
            float bx0 = bottom.Min(p => p.x), bx1 = bottom.Max(p => p.x), bz0 = bottom.Min(p => p.z), bz1 = bottom.Max(p => p.z);
            var axis = new Vector3((bx0 + bx1) * 0.5f, 0f, (bz0 + bz1) * 0.5f);
            // Body radius from the middle slice's extent along the axis perpendicular to the handle side.
            var mid = pts.Where(p => p.y > minY + h * 0.35f && p.y < minY + h * 0.65f).ToList();
            var far = mid.OrderByDescending(p => new Vector2(p.x - axis.x, p.z - axis.z).sqrMagnitude).First();
            var handle = new Vector3(far.x - axis.x, 0f, far.z - axis.z);
            var perp = new Vector3(-handle.z, 0f, handle.x).normalized;
            float bodyR = mid.Max(p => Mathf.Abs(Vector3.Dot(new Vector3(p.x - axis.x, 0f, p.z - axis.z), perp)));
            bool hasHandle = handle.magnitude > bodyR * 1.2f;
            float yaw = hasHandle ? Mathf.Atan2(handle.z, handle.x) * Mathf.Rad2Deg : 0f;   // rotate handle onto +x

            // Match the body diameter to the shared contact/collider volume, so the visible surface is where
            // touches and grabs register on every mug (heights then differ by a centimetre or two).
            float scale = Mathf.Min(TargetDiameter / Mathf.Max(0.001f, bodyR * 2f), MaxHeight / Mathf.Max(0.001f, h));
            model.transform.localScale = Vector3.one * scale;
            model.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            model.transform.localPosition = model.transform.localRotation * (-(axis + Vector3.up * minY) * scale);

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{name}.prefab");
            Object.DestroyImmediate(root);
            info = $"{name} scale {scale:F2}, body Ø {bodyR * 2 * scale * 100:F1} cm, height {h * scale * 100:F1} cm, handle {(hasHandle ? $"reach {handle.magnitude * scale * 100:F1} cm, rotated {yaw:F0}° to +x" : "none")}";
            return prefab;
        }
    }
}
