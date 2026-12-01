using TMPro;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Common placement pad for the pick & place task: a flat virtual marker on the real table with no collider
    /// and no snapping. Evaluates containment (base reference inside the pad bounds and vertical tolerance),
    /// tilt and speed for the stability check.
    /// </summary>
    public class PlacementPad : MonoBehaviour
    {
        [SerializeField] Transform m_Visual;
        [SerializeField] Renderer m_Renderer;
        Vector2 m_Size = new Vector2(0.14f, 0.14f);
        TextMeshPro m_Label;
        bool m_Visible = true;

        public Vector2 Size => m_Size;
        public Pose Pose => new Pose(transform.position, transform.rotation);

        public void Configure(Transform visual, Renderer renderer) { m_Visual = visual; m_Renderer = renderer; }
        public Renderer Surface => m_Renderer;

        public void Place(Pose pose, Vector2 size)
        {
            m_Size = size;
            transform.SetPositionAndRotation(pose.position, pose.rotation);
            if (m_Visual) m_Visual.localScale = new Vector3(size.x, 1f, size.y);
            if (m_Label) m_Label.rectTransform.sizeDelta = size * 0.85f;
        }

        public void SetVisible(bool v)
        {
            m_Visible = v;
            if (m_Renderer) m_Renderer.enabled = v;
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = v;
        }

        /// <summary>Text printed flat on the square, readable from the participant's seat (e.g. "PLACE HERE").</summary>
        public void SetLabel(string text)
        {
            if (string.IsNullOrEmpty(text)) { if (m_Label) m_Label.gameObject.SetActive(false); return; }
            if (!m_Label)
            {
                var go = new GameObject("Pad Label");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 0.0025f, 0f);
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // lies on the table, top edge away from the participant
                m_Label = go.AddComponent<TextMeshPro>();
                m_Label.alignment = TextAlignmentOptions.Center;
                m_Label.fontStyle = FontStyles.Bold;
                m_Label.color = new Color(1f, 1f, 1f, 0.95f);
                m_Label.enableAutoSizing = true;
                m_Label.fontSizeMin = 0.05f;
                m_Label.fontSizeMax = 0.22f;
            }
            m_Label.gameObject.SetActive(true);
            m_Label.text = text;
            m_Label.rectTransform.sizeDelta = m_Size * 0.85f;
            var r = m_Label.GetComponent<Renderer>();
            if (r) r.enabled = m_Visible;
        }

        public PlacementSample Evaluate(ProtocolConfig cfg, StudyMug mug, Pose table)
        {
            if (!mug || cfg == null) return default;
            return PlacementEvaluator.Evaluate(cfg, Pose, m_Size, mug.transform.position, mug.transform.up,
                mug.Speed, mug.AngularSpeedDeg, mug.IsSelected, table);
        }
    }
}
