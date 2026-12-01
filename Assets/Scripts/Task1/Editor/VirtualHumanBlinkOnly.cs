using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace XRStudy.Task1.Editor
{
    /// <summary>
    /// On import of the virtual humans (Assets/ThirdParty/VirtualHumans/), removes every facial blend shape except the
    /// ones <see cref="AgentLookAt"/> uses: the eye blinks and the relaxed resting expression (slight smile, cheek raise,
    /// inner brow raise, eye squint). The characters have ~100 facial shapes; keeping only these keeps the Quest build small.
    /// </summary>
    public class VirtualHumanBlinkOnly : AssetPostprocessor
    {
        public override uint GetVersion() => 3;

        static readonly string[] k_Keep = { "Blink", "Mouth_Smile_L", "Mouth_Smile_R", "Cheek_Raise", "Brow_Raise_Inner", "Brow_Raise_Outer", "Eye_Squint" };

        static bool Keep(string name)
        {
            foreach (var k in k_Keep) if (name.IndexOf(k, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.StartsWith(VirtualHumanSetup.Root + "/")) return;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (!mesh || mesh.blendShapeCount == 0) continue;
                var keep = new List<(string name, List<(float w, Vector3[] v)> frames)>();
                int n = mesh.vertexCount;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i);
                    if (!Keep(name)) continue;
                    var frames = new List<(float, Vector3[])>();
                    for (int f = 0; f < mesh.GetBlendShapeFrameCount(i); f++)
                    {
                        var v = new Vector3[n];
                        mesh.GetBlendShapeFrameVertices(i, f, v, null, null);
                        frames.Add((mesh.GetBlendShapeFrameWeight(i, f), v));
                    }
                    keep.Add((name, frames));
                }
                mesh.ClearBlendShapes();
                foreach (var (name, frames) in keep)
                    foreach (var (w, v) in frames) mesh.AddBlendShapeFrame(name, w, v, null, null);
            }
        }
    }
}
