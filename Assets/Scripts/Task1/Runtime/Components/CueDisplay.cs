using TMPro;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Large cue command just above the mugs ("Pick up your mug"), with an optional smaller second line
    /// ("and put it on the white square"). Same place, size and style on every trial; it appears on the cue frame
    /// (the logged cue onset) and disappears at the response.
    /// </summary>
    public class CueDisplay : MonoBehaviour
    {
        [SerializeField] TextMeshPro m_Text;
        [SerializeField] Renderer m_Backing;
        Vector2 m_TextSize;
        Vector3 m_BackingScale;
        bool m_Measured;

        public string Current => m_Text && m_Text.gameObject.activeSelf ? m_Text.text : "";

        public void Configure(TextMeshPro text, Renderer backing) { m_Text = text; m_Backing = backing; }

        public void Show(string command, string secondLine = "")
        {
            if (!m_Text) return;
            if (!m_Measured)
            {
                DrawOnTop();
                m_TextSize = m_Text.rectTransform.sizeDelta;
                m_BackingScale = m_Backing ? m_Backing.transform.localScale : Vector3.one;
                m_Measured = true;
            }
            bool two = !string.IsNullOrEmpty(secondLine);
            m_Text.text = two ? $"{command}\n<size=62%><color=#D8DEE6>{secondLine}</color></size>" : command;
            float grow = two ? 1.7f : 1f;
            m_Text.rectTransform.sizeDelta = new Vector2(Mathf.Max(m_TextSize.x, two ? 0.56f : m_TextSize.x), m_TextSize.y * grow);
            if (m_Backing)
                m_Backing.transform.localScale = new Vector3(Mathf.Max(m_BackingScale.x, two ? 0.6f : m_BackingScale.x), m_BackingScale.y * grow, m_BackingScale.z);
            m_Text.gameObject.SetActive(true);
            if (m_Backing) m_Backing.enabled = true;
        }

        /// <summary>
        /// Near-opaque background, and backing + text drawn after the scene with depth testing off, so no part of the
        /// agent (or anything else) can ever cut through the cue. Same in both agent conditions.
        /// </summary>
        void DrawOnTop()
        {
            if (m_Backing)
            {
                var m = m_Backing.material;   // instance
                var c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
                c.a = 0.96f;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); else m.color = c;
                if (m.HasProperty("_ZTest")) m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                m.renderQueue = 3500;
            }
            if (m_Text)
            {
                var fm = m_Text.fontMaterial;   // instance
                if (fm.HasProperty("_ZTestMode")) fm.SetFloat("_ZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
                fm.renderQueue = 3501;
            }
        }

        public void Hide()
        {
            if (m_Text) m_Text.gameObject.SetActive(false);
            if (m_Backing) m_Backing.enabled = false;
        }
    }
}
