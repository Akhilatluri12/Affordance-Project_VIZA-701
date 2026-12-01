using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Invisible, depth-only stand-in for the real table (near edge at the table origin, across the table). Virtual
    /// content behind or under it is hidden, so passthrough shows the real table in front of the agent.
    /// By default it is a slab matching the real table top (<see cref="slabThickness_m"/>), so - as with a real person at
    /// an open table - the agent's legs and feet show under the table top. <see cref="farPanelHeight_m"/> adds a panel
    /// under the far edge for tables with a modesty panel; <see cref="occludeToFloor"/> restores the old solid box.
    /// </summary>
    public class TableOccluder : MonoBehaviour
    {
        [SerializeField] Transform m_Box;
        [SerializeField] BoxCollider m_Surface;

        [Tooltip("Thickness of the real table top (m). The occluder hides only this slab.")]
        public float slabThickness_m = 0.04f;
        [Tooltip("Height of a panel under the table's far edge (m), for tables with a modesty panel. 0 = none.")]
        public float farPanelHeight_m = 0f;
        [Tooltip("Old behaviour: a solid box from the table top down to the floor (hides everything under the table).")]
        public bool occludeToFloor = false;

        Transform m_Panel;

        public void Configure(Transform box, BoxCollider surface = null) { m_Box = box; m_Surface = surface; }

        /// <summary>Width/depth of the real table; the table surface is at the origin's height above the floor.</summary>
        public void Apply(Pose tableOrigin, float width, float depth)
        {
            if (!m_Box) return;
            float height = occludeToFloor ? Mathf.Max(0.05f, tableOrigin.position.y) : Mathf.Clamp(slabThickness_m, 0.005f, tableOrigin.position.y);
            m_Box.SetPositionAndRotation(tableOrigin.position + tableOrigin.rotation * new Vector3(0f, -height * 0.5f - 0.004f, depth * 0.5f), tableOrigin.rotation);
            m_Box.localScale = new Vector3(width, height, depth);

            bool panel = !occludeToFloor && farPanelHeight_m > 0.01f;
            if (panel && !m_Panel)
            {
                m_Panel = Instantiate(m_Box.gameObject, m_Box.parent).transform;
                m_Panel.name = "Far Panel Occluder";
                foreach (var c in m_Panel.GetComponentsInChildren<Collider>()) Destroy(c);
            }
            if (m_Panel)
            {
                m_Panel.gameObject.SetActive(panel);
                if (panel)
                {
                    float ph = Mathf.Min(farPanelHeight_m, tableOrigin.position.y);
                    m_Panel.SetPositionAndRotation(tableOrigin.position + tableOrigin.rotation * new Vector3(0f, -ph * 0.5f - 0.004f, depth - 0.01f), tableOrigin.rotation);
                    m_Panel.localScale = new Vector3(width, ph, 0.02f);
                }
            }

            // Physical stand-in for the real table top so released mugs rest on it (pick & place). Unchanged.
            if (m_Surface)
            {
                m_Surface.transform.SetPositionAndRotation(tableOrigin.position + tableOrigin.rotation * new Vector3(0f, -0.01f, depth * 0.5f), tableOrigin.rotation);
                m_Surface.size = new Vector3(width, 0.02f, depth);
                m_Surface.center = Vector3.zero;
            }
        }
    }
}
