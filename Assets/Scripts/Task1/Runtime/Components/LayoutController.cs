using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Places mugs, the hand-rest marker, the agent and panels from a <see cref="StudyLayout"/> asset relative
    /// to the calibrated table origin. Draws the active layout's slots as gizmos in the Editor.
    /// </summary>
    public class LayoutController : MonoBehaviour
    {
        [SerializeField] TableCalibration m_Table;
        [SerializeField] TableOccluder m_Occluder;
        [SerializeField] PlacementPad m_Pad;
        [SerializeField] CueDisplay m_CueDisplay;
        bool m_PadVisible;
        public float tableWidth_m = 1.2f, tableDepth_m = 0.8f;
        [Tooltip("Agent chair (anchor) distance behind the real table's far edge (m): his chest is then about 30 cm behind the far edge.")]
        public float agentSeatBehindFarEdge_m = 0.30f;

        [Header("Protected task area (the agent never enters it)")]
        [Tooltip("Margin around the oval, the mug slots and the square (m).")]
        public float taskAreaMargin_m = 0.10f;
        [Tooltip("Height of the task area above the table top (m).")]
        public float taskAreaHeight_m = 0.40f;
        [Tooltip("Further clearance between the task area and any part of the agent (m).")]
        public float agentClearance_m = 0.10f;
        [Tooltip("Mug radius used for the slots (m).")]
        public float mugRadius_m = 0.045f;
        [Tooltip("The agent's hands (wrists) rest this far inside the table's far edge (m), if that keeps them beyond the task area.")]
        public float handInsetFromFarEdge_m = 0.05f;
        [Tooltip("How far the fingers reach beyond the wrist toward the participant when the hands rest on the table (m).")]
        public float fingerReach_m = 0.14f;
        [Tooltip("The chair always stands at least this far beyond the agent clearance line (m), even at a shallow table, so his arms in his lap stay clear of the task area.")]
        public float agentMinSeatBeyondClearance_m = 0.25f;
        [Tooltip("How far the chair (back) extends behind the agent anchor (m).")]
        public float chairBehindAnchor_m = 0.25f;
        [Tooltip("Clearance between the chair and a wall (m).")]
        public float wallClearance_m = 0.10f;
        [Header("Instruction cards: one zone beside the agent, the same in both conditions")]
        [Tooltip("Nominal seated eye point in table coordinates (x, height above the table, z), used until the participant's eye is measured.")]
        public Vector3 participantEye_m = new Vector3(0f, 0.45f, -0.3f);
        [Tooltip("Cards on the participant's right of the agent (false = left).")]
        public bool cardsOnRight = true;
        [Tooltip("Distance the cards' size was designed for (m): the size scales with distance so the text keeps its angular size.")]
        public float cardReferenceDistance_m = 1.3f;
        [Tooltip("Card plane: this far beyond the task area's far side (m).")]
        public float cardBeyondTaskArea_m = 0.10f;
        [Tooltip("Clearance between the cards and the agent's rendered silhouette (m, at the agent).")]
        public float cardAgentClearance_m = 0.10f;
        [Tooltip("Cards stay within this angle above the participant's gaze toward the task area (deg).")]
        public float cardMaxAboveGaze_deg = 28f;
        [Tooltip("Vertical clearance above the mugs where the cards line up with them on screen (deg).")]
        public float cardMugClearance_deg = 3f;
        [Tooltip("Card sizes at the reference distance (m): width, header (Study / Block / Trial) height, cue height (two lines), gap.")]
        public float cardWidth_m = 0.6f, cardHeaderHeight_m = 0.11f, cardCueHeight_m = 0.128f, cardGap_m = 0.012f;

        Vector3 m_EyeTable;
        bool m_EyeSet, m_HasAgentBounds;
        Bounds m_AgentBoundsTable;
        readonly List<Vector3> m_AgentPoints = new List<Vector3>();   // rendered points above the table top, relative to the chair anchor
        Pose m_TablePoseForCards;
        /// <summary>Card placement (world): header bottom-centre and cue centre; and the scale applied to both.</summary>
        public Pose HeaderCardPose { get; private set; }
        public Pose CueCardPose { get; private set; }
        public float CardScale { get; private set; } = 1f;
        public bool AgentBoundsMeasured => m_HasAgentBounds;
        public string LastCardDebug { get; private set; } = "";
        Transform m_FarEdgeMarker;

        /// <summary>Real table depth: measured on the calibration check page, else the protocol's realTableDepth_m.</summary>
        public float TableDepth => m_Table && m_Table.Data != null && m_Table.Data.depth_m > 0f ? m_Table.Data.depth_m : tableDepth_m;

        /// <summary>Agent anchor on the table plane: layout x, just behind the real far edge.</summary>
        public Vector2 AgentPosition(StudyLayout layout) =>
            new Vector2(layout.agentPosition_m.x, Mathf.Max(TableDepth + agentSeatBehindFarEdge_m, AgentMinZ(layout) + agentMinSeatBeyondClearance_m));

        /// <summary>
        /// Protected task area on the table plane (table coordinates, metres; x = across, y of the Rect = z toward the far edge):
        /// the hand-rest oval, the three mug slots, the destination square and the reach path from the participant's edge,
        /// plus <see cref="taskAreaMargin_m"/>. It extends <see cref="taskAreaHeight_m"/> above the table top.
        /// </summary>
        public Rect TaskArea(StudyLayout layout)
        {
            if (!layout) layout = Current;
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, maxZ = 0f;
            void Add(float x0, float x1, float z1) { minX = Mathf.Min(minX, x0); maxX = Mathf.Max(maxX, x1); maxZ = Mathf.Max(maxZ, z1); }
            Add(layout.handRestPosition_m.x - layout.handRestSize_m.x * 0.5f, layout.handRestPosition_m.x + layout.handRestSize_m.x * 0.5f, layout.handRestPosition_m.y + layout.handRestSize_m.y * 0.5f);
            Add(layout.padPosition_m.x - layout.padSize_m.x * 0.5f, layout.padPosition_m.x + layout.padSize_m.x * 0.5f, layout.padPosition_m.y + layout.padSize_m.y * 0.5f);
            foreach (var slot in layout.slots) Add(slot.position_m.x - mugRadius_m, slot.position_m.x + mugRadius_m, slot.position_m.y + mugRadius_m);
            // The reach path runs from the participant's edge (z = 0) to all of these.
            return Rect.MinMaxRect(minX - taskAreaMargin_m, 0f, maxX + taskAreaMargin_m, maxZ + taskAreaMargin_m);
        }

        /// <summary>No part of the agent may come closer to the participant's edge than this (table z, metres).</summary>
        public float AgentMinZ(StudyLayout layout) => TaskArea(layout).yMax + agentClearance_m;

        /// <summary>Hands rest on the table top only if that keeps them beyond the task area; otherwise in the lap.</summary>
        public bool HandsOnTable(StudyLayout layout, out float inset)
        {
            // Even the fingertips must stay beyond the task area + clearance.
            inset = Mathf.Min(handInsetFromFarEdge_m, TableDepth - AgentMinZ(layout) - fingerReach_m);
            return inset >= 0.02f;
        }

        /// <summary>Floor space the agent and chair need behind the table's far edge, including the wall clearance (m).</summary>
        public float SpaceNeededBehindTable(StudyLayout layout) => (AgentPosition(layout ? layout : Current).y - TableDepth) + chairBehindAnchor_m + wallClearance_m;

        /// <summary>
        /// Room fit for the agent: the table depth (hands on the table or in the lap) and the floor space behind the far
        /// edge (chair + clearance). Returns false with a warning for the experimenter when the space is not enough or unknown.
        /// </summary>
        public bool RoomFit(StudyLayout layout, float spaceBehind_m, out string message)
        {
            if (!layout) layout = Current;
            float need = SpaceNeededBehindTable(layout);
            var sb = new System.Text.StringBuilder();
            bool ok = true;
            if (spaceBehind_m <= 0f) { ok = false; sb.Append("Enter the measured space behind the table (far edge to the wall or furniture). "); }
            else if (spaceBehind_m < need - 0.001f)
            {
                ok = false;
                sb.Append($"Not enough space behind the table for Alex ({spaceBehind_m * 100f:0} cm, needs {need * 100f:0} cm). Move the table about {(need - spaceBehind_m) * 100f:0} cm from the wall. ");
            }
            if (layout && !HandsOnTable(layout, out _))
                sb.Append($"The table is {TableDepth * 100f:0} cm deep, so Alex's hands rest in his lap (on the table needs {(AgentMinZ(layout) + fingerReach_m + 0.02f) * 100f:0} cm). ");
            message = sb.ToString().Trim();
            return ok;
        }
        [SerializeField] StudyMug[] m_Mugs = new StudyMug[3];
        [SerializeField] HandRestMarker m_HandRest;
        [SerializeField] AgentPresenceController m_Agent;
        [SerializeField] Transform m_InstructionPanel;
        [SerializeField] Transform m_ExperimenterPanel;
        [Tooltip("Layout drawn as gizmos in the Editor (and applied at Start until a session sets one).")]
        [SerializeField] StudyLayout m_PreviewLayout;

        public StudyLayout Current { get; private set; }
        public int OrderIndex { get; private set; }
        public StudyMug[] Mugs => m_Mugs;
        public HandRestMarker HandRest => m_HandRest;
        public TableCalibration Table => m_Table;
        public PlacementPad Pad => m_Pad;

        public void SetPad(PlacementPad pad) => m_Pad = pad;
        public void SetCueDisplay(CueDisplay cue) => m_CueDisplay = cue;

        /// <summary>Pick & place shows the pad and makes mugs grabbable; touch hides it and fixes the mugs.</summary>
        public void SetTask(StudyTask task)
        {
            m_PadVisible = task == StudyTask.PickPlace;
            if (m_Pad) m_Pad.SetVisible(m_PadVisible);
            foreach (var m in m_Mugs) if (m) m.SetGrabbable(task == StudyTask.PickPlace);
        }

        public void Configure(TableCalibration table, StudyMug[] mugs, HandRestMarker rest, AgentPresenceController agent,
            Transform instructionPanel, Transform experimenterPanel, StudyLayout preview)
        {
            m_Table = table; m_Mugs = mugs; m_HandRest = rest; m_Agent = agent;
            m_InstructionPanel = instructionPanel; m_ExperimenterPanel = experimenterPanel; m_PreviewLayout = preview;
        }

        /// <summary>
        /// A thin bright line where the app thinks the real table's far edge is (shown on the calibration check page).
        /// The line should lie on the real far edge; the agent is seated just behind it.
        /// </summary>
        public void ShowFarEdgeMarker(bool show)
        {
            if (show && !m_FarEdgeMarker)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Far Edge Marker";
                Destroy(go.GetComponent<Collider>());
                var src = m_Pad ? m_Pad.Surface : null;
                var r = go.GetComponent<Renderer>();
                if (src && src.sharedMaterial) r.sharedMaterial = new Material(src.sharedMaterial);
                var c = new Color(1f, 0.55f, 0.1f);
                if (r.sharedMaterial.HasProperty("_BaseColor")) r.sharedMaterial.SetColor("_BaseColor", c);
                if (r.sharedMaterial.HasProperty("_Color")) r.sharedMaterial.SetColor("_Color", c);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_FarEdgeMarker = go.transform;
                m_FarEdgeMarker.SetParent(transform, true);
            }
            if (m_FarEdgeMarker)
            {
                m_FarEdgeMarker.gameObject.SetActive(show);
                if (show && m_Table) PlaceFarEdgeMarker(m_Table.TablePose);
            }
        }

        void PlaceFarEdgeMarker(Pose table)
        {
            if (!m_FarEdgeMarker) return;
            m_FarEdgeMarker.SetPositionAndRotation(StudyLayout.TableToWorld(table, new Vector2(0f, TableDepth - 0.006f), 0.002f), table.rotation);
            m_FarEdgeMarker.localScale = new Vector3(Mathf.Min(tableWidth_m, 1.0f), 0.004f, 0.012f);
        }

        // ------------------------------------------------------------------ instruction cards

        /// <summary>The participant's seated eye position (world), measured during practice; fixed for the session.</summary>
        public void SetParticipantEye(Vector3 eyeWorld)
        {
            var t = m_Table ? m_Table.TablePose : new Pose(transform.position, transform.rotation);
            m_EyeTable = Quaternion.Inverse(t.rotation) * (eyeWorld - t.position);
            m_EyeSet = true;
            PlaceCards(t);
        }

        /// <summary>
        /// Measures the agent's actual rendered silhouette (baked skinned meshes + chair) in table coordinates, so the cards
        /// clear the real head and shoulders after any recalibration or avatar change. Call while the agent is visible.
        /// </summary>
        public void MeasureAgentBounds()
        {
            if (!m_Agent || !m_Table) return;
            var root = m_Agent.AgentRoot;
            if (!root || !root.activeInHierarchy) return;
            var t = m_Table.TablePose; var inv = Quaternion.Inverse(t.rotation);
            var b = new Bounds(); bool any = false;
            var mesh = new Mesh();
            m_AgentPoints.Clear();
            var anchor = AgentAnchorTable(Current ? Current : m_PreviewLayout, t);
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.BakeMesh(mesh, true);
                    var m = smr.transform.localToWorldMatrix; var v = mesh.vertices;
                    for (int i = 0; i < v.Length; i += 2)
                    {
                        var p = inv * (m.MultiplyPoint3x4(v[i]) - t.position);
                        if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                        if (p.y >= -0.02f && (i % 16) == 0) m_AgentPoints.Add(p - anchor);
                    }
                }
                else
                {
                    var wb = r.bounds;
                    foreach (var c in Corners(wb)) { var p = inv * (c - t.position); if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p); if (p.y >= -0.02f) m_AgentPoints.Add(p - anchor); }
                }
            }
            Destroy(mesh);
            if (!any) return;
            // Stored relative to the chair (anchor on the floor), so it stays right after a recalibration.
            m_AgentBoundsTable = new Bounds(b.center - anchor, b.size); m_HasAgentBounds = true;
            PlaceCards(t);
        }

        Vector3 AgentAnchorTable(StudyLayout layout, Pose table) { var a = AgentPosition(layout); return new Vector3(a.x, -table.position.y, a.y); }

        static Vector3[] Corners(Bounds b) => new[]
        {
            b.min, b.max, new Vector3(b.min.x, b.min.y, b.max.z), new Vector3(b.min.x, b.max.y, b.min.z), new Vector3(b.max.x, b.min.y, b.min.z),
            new Vector3(b.min.x, b.max.y, b.max.z), new Vector3(b.max.x, b.min.y, b.max.z), new Vector3(b.max.x, b.max.y, b.min.z),
        };

        /// <summary>The agent's silhouette in table coordinates: measured, or estimated from the placement until measured.</summary>
        Bounds AgentBoundsTable(StudyLayout layout, Pose table)
        {
            if (m_HasAgentBounds) return new Bounds(m_AgentBoundsTable.center + AgentAnchorTable(layout, table), m_AgentBoundsTable.size);
            float z = AgentPosition(layout).y, floor = -table.position.y;
            var b = new Bounds(); b.SetMinMax(new Vector3(-0.42f, floor, z - 0.45f), new Vector3(0.42f, floor + 1.35f, z + 0.35f));
            return b;
        }

        /// <summary>
        /// Places the header (Study / Block / Trial and instruction pages) and the cue card as one stack beside the agent:
        /// in a plane just beyond the task area's far side, outside the agent's silhouette (+ clearance) as seen from the
        /// participant's seated eye, never lined up with the mugs or the square (raised above them where they line up), and
        /// within <see cref="cardMaxAboveGaze_deg"/> above the gaze toward the task area. Sizes scale with distance so the
        /// text keeps (at least) its angular size. Depends only on the table, the agent's placement and the participant's
        /// eye - identical in both conditions.
        /// </summary>
        void PlaceCards(Pose table)
        {
            var layout = Current ? Current : m_PreviewLayout;
            if (!layout) return;
            m_TablePoseForCards = table;
            Vector3 E = m_EyeSet ? m_EyeTable : participantEye_m;
            float side = cardsOnRight ? 1f : -1f;
            float Az(Vector3 p) => Mathf.Atan2(p.x - E.x, p.z - E.z) * Mathf.Rad2Deg * side;
            float El(Vector3 p) => Mathf.Atan2(p.y - E.y, new Vector2(p.x - E.x, p.z - E.z).magnitude) * Mathf.Rad2Deg;

            var area = TaskArea(layout);
            float planeZ = area.yMax + cardBeyondTaskArea_m;
            var agent = AgentBoundsTable(layout, table);
            // The agent's silhouette above the table top (what can appear beside a card): measured points, or an estimate.
            var anchorNow = AgentAnchorTable(layout, table);
            IEnumerable<Vector3> pts = m_HasAgentBounds && m_AgentPoints.Count > 0 ? m_AgentPoints.Select(q => q + anchorNow)
                : Corners(agent).Select(c => new Vector3(Mathf.Clamp(c.x, -0.30f, 0.30f), Mathf.Max(c.y, 0f), Mathf.Max(c.z, anchorNow.z - 0.35f)));
            float alexEdge = float.NegativeInfinity, alexDist = 1f;
            foreach (var c in pts) { float a = Az(c); if (a > alexEdge) { alexEdge = a; alexDist = new Vector2(c.x - E.x, c.z - E.z).magnitude; } }
            float inner = alexEdge + Mathf.Atan2(cardAgentClearance_m, alexDist) * Mathf.Rad2Deg;
            // Mugs (8 cm, 11 cm tall) and the square, as seen from the eye.
            float mugEdge = float.NegativeInfinity, mugTop = float.NegativeInfinity;
            foreach (var slot in layout.slots)
                foreach (var dx in new[] { -mugRadius_m, mugRadius_m })
                    foreach (var dz in new[] { -mugRadius_m, mugRadius_m })
                    {
                        var p = new Vector3(slot.position_m.x + dx, 0.11f, slot.position_m.y + dz);
                        mugEdge = Mathf.Max(mugEdge, Az(p)); mugTop = Mathf.Max(mugTop, El(p));
                    }
            float gaze = El(new Vector3(0f, 0f, (area.yMin + area.yMax) * 0.5f));
            float topLimit = gaze + cardMaxAboveGaze_deg;

            // Distance and size at the card plane.
            float Dist(float az, float el) => Mathf.Max(0.3f, (planeZ - E.z) / Mathf.Max(0.2f, Mathf.Cos(az * Mathf.Deg2Rad) * Mathf.Cos(el * Mathf.Deg2Rad)));
            float wAng = 0f, hAng = 0f, D = 1f, s = 1f, azC = 0f, bottom = 0f;
            for (int iter = 0; iter < 3; iter++)   // size depends on distance, distance on direction
            {
                s = D / cardReferenceDistance_m;
                wAng = 2f * Mathf.Atan2(cardWidth_m * s * 0.5f, D) * Mathf.Rad2Deg;
                hAng = Mathf.Atan2((cardHeaderHeight_m + cardGap_m + cardCueHeight_m) * s, D) * Mathf.Rad2Deg;
                float innerHere = inner;
                azC = innerHere + wAng * 0.5f;
                // Never below the table top (the card stands above the table, beyond the task area) ...
                float horiz = (planeZ - E.z) / Mathf.Max(0.2f, Mathf.Cos(azC * Mathf.Deg2Rad));
                float tableTop = Mathf.Atan2(0.03f - E.y, horiz) * Mathf.Rad2Deg;
                // ... and, where the card lines up with the mugs on screen, above them. As low as that allows (closest to
                // the gaze toward the task area); never higher than topLimit unless the table top forces it.
                bool lineUp = innerHere - wAng * 0f < mugEdge + 2f;
                bottom = Mathf.Max(tableTop, lineUp ? mugTop + cardMugClearance_deg : -90f);
                D = Dist(azC, bottom + hAng * 0.5f);
            }
            CardScale = s;
            LastCardDebug = $"eye {E:F2} alexEdge {alexEdge:F1} inner {inner:F1} mugEdge {mugEdge:F1} mugTop {mugTop:F1} gaze {gaze:F1} topLimit {topLimit:F1} azC {azC:F1} bottom {bottom:F1} hAng {hAng:F1} wAng {wAng:F1} D {D:F2} s {s:F2} agent {agent.min:F2}-{agent.max:F2} measured {m_HasAgentBounds}";
            Vector3 Dir(float azSigned, float el) { float a = azSigned * Mathf.Deg2Rad, e = el * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e)); }
            float cueH = cardCueHeight_m * s, gap = cardGap_m * s;
            Vector3 centreDir = Dir(azC * side, bottom + hAng * 0.5f);
            Vector3 centre = E + centreDir * D;
            var rotT = Quaternion.LookRotation(centreDir, Vector3.up);   // card faces the eye
            Vector3 up = rotT * Vector3.up;
            float stackH = (cardHeaderHeight_m + cardGap_m + cardCueHeight_m) * s;
            Vector3 stackBottom = centre - up * stackH * 0.5f;
            Vector3 cueCentre = stackBottom + up * cueH * 0.5f;
            Vector3 headerBottom = stackBottom + up * (cueH + gap);
            var rot = table.rotation * rotT;
            CueCardPose = new Pose(table.position + table.rotation * cueCentre, rot);
            HeaderCardPose = new Pose(table.position + table.rotation * headerBottom, rot);
            if (m_CueDisplay)
            {
                m_CueDisplay.transform.SetPositionAndRotation(CueCardPose.position, CueCardPose.rotation);
                m_CueDisplay.transform.localScale = Vector3.one * s;
            }
            if (m_InstructionPanel)
            {
                // The panel grows upward from its bottom edge, so instruction pages never cover the cue card below it.
                if (m_InstructionPanel.Find("Background") is RectTransform bg && bg.pivot != new Vector2(0.5f, 0f))
                {
                    bg.pivot = new Vector2(0.5f, 0f);
                    bg.anchoredPosition = Vector2.zero;
                }
                m_InstructionPanel.SetPositionAndRotation(HeaderCardPose.position, HeaderCardPose.rotation);
                m_InstructionPanel.localScale = Vector3.one * 0.001f * s;
            }
        }

        public void SetOccluder(TableOccluder occluder, float width, float depth) { m_Occluder = occluder; tableWidth_m = width; tableDepth_m = depth; }

        public StudyMug MugFor(Owner o)
        {
            foreach (var m in m_Mugs) if (m && m.Owner == o) return m;
            return null;
        }

        public void Apply(StudyLayout layout, int orderIndex)
        {
            if (!layout) return;
            Current = layout;
            OrderIndex = orderIndex;
            ResetMugsToSlots();
            var table = m_Table.TablePose;
            if (m_Occluder) m_Occluder.Apply(table, tableWidth_m, TableDepth);
            PlaceFarEdgeMarker(table);
            PlaceCards(table);
            if (m_Pad)
            {
                m_Pad.Place(new Pose(StudyLayout.TableToWorld(table, layout.padPosition_m, 0.0015f), table.rotation), layout.padSize_m);
                m_Pad.SetVisible(m_PadVisible);
            }
            if (m_HandRest)
            {
                m_HandRest.transform.SetPositionAndRotation(StudyLayout.TableToWorld(table, layout.handRestPosition_m, 0.001f), table.rotation);
                m_HandRest.SetSize(layout.handRestSize_m);
            }
            if (m_Agent)
            {
                m_Agent.Place(StudyLayout.TableToWorld(table, AgentPosition(layout)), StudyLayout.YawToWorld(table, layout.agentYaw_deg), table.position.y,
                    StudyLayout.TableToWorld(table, new Vector2(layout.agentPosition_m.x, TableDepth)));
                // Hands rest beyond the protected task area, or in the lap if the table is too shallow for that.
                bool onTable = HandsOnTable(layout, out float inset);
                m_Agent.SetHandRest(onTable, inset);
                m_Agent.SetPresent(layout.showAgent);
            }

            if (m_ExperimenterPanel)
            {
                Vector3 p = StudyLayout.TableToWorld(table, new Vector2(layout.experimenterPanelPosition_m.x, layout.experimenterPanelPosition_m.z), layout.experimenterPanelPosition_m.y);
                Vector3 look = p - StudyLayout.TableToWorld(table, new Vector2(0f, -0.3f), 0.45f); look.y = 0f;
                m_ExperimenterPanel.SetPositionAndRotation(p, Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look.normalized : table.rotation * Vector3.forward));
            }
        }

        /// <summary>Puts every mug back exactly on its slot (also used if a mug is ever displaced).</summary>
        public void ResetMugsToSlots()
        {
            if (!Current) return;
            var table = m_Table.TablePose;
            foreach (var mug in m_Mugs)
                if (mug) mug.ResetToSlot(Current.SlotPose(table, SlotIndexOf(mug)));
        }

        /// <summary>
        /// The slot this mug stands in: fixed by its identity (which physical mug it is) and the participant's mug
        /// arrangement, never by its ownership role.
        /// </summary>
        public int SlotIndexOf(StudyMug mug) => Current ? Current.SlotOf(mug.IdentityKey, OrderIndex) : 0;

        public string SlotNameOf(StudyMug mug) => Current && mug ? Current.slots[SlotIndexOf(mug)].slotName : "";

        /// <summary>Slot pose of this mug under the current layout and order.</summary>
        public Pose SlotPoseOf(StudyMug mug)
        {
            if (!Current || !mug) return mug ? new Pose(mug.transform.position, mug.transform.rotation) : default;
            return Current.SlotPose(m_Table.TablePose, SlotIndexOf(mug));
        }

        public List<Vector3> SlotPositions()
        {
            var list = new List<Vector3>();
            if (!Current) return list;
            for (int i = 0; i < Current.slots.Count; i++) list.Add(Current.SlotPose(m_Table.TablePose, i).position);
            return list;
        }

        void OnDrawGizmos()
        {
            var layout = Current ? Current : m_PreviewLayout;
            if (!layout || layout.slots == null) return;
            var table = m_Table ? m_Table.TablePose : new Pose(transform.position, transform.rotation);
            Gizmos.color = Color.white;
            Gizmos.DrawLine(StudyLayout.TableToWorld(table, new Vector2(-0.6f, 0f)), StudyLayout.TableToWorld(table, new Vector2(0.6f, 0f)));
            for (int i = 0; i < layout.slots.Count; i++)
            {
                var s = layout.slots[i];
                Owner o = layout.OwnerAtSlot(i, Current ? OrderIndex : 0);
                Gizmos.color = o == Owner.Owned ? new Color(0.36f, 0.62f, 1f) : o == Owner.Neutral ? new Color(0.42f, 0.8f, 0.45f) : new Color(0.93f, 0.4f, 0.4f);
                var pose = layout.SlotPose(table, i);
                Gizmos.DrawWireSphere(pose.position + Vector3.up * 0.05f, 0.045f);
                Gizmos.DrawLine(pose.position + Vector3.up * 0.05f, pose.position + Vector3.up * 0.05f + pose.rotation * Vector3.right * 0.07f);
            }
            Gizmos.color = new Color(0.85f, 0.85f, 0.85f);
            Gizmos.DrawWireCube(StudyLayout.TableToWorld(table, layout.padPosition_m), new Vector3(layout.padSize_m.x, 0.002f, layout.padSize_m.y));
            Gizmos.color = new Color(0.18f, 0.37f, 0.5f);
            Gizmos.DrawWireCube(StudyLayout.TableToWorld(table, layout.handRestPosition_m), new Vector3(layout.handRestSize_m.x, 0.002f, layout.handRestSize_m.y));
            {
                var ta = TaskArea(layout);
                Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
                Vector3 c0 = StudyLayout.TableToWorld(table, new Vector2(ta.center.x, ta.center.y), taskAreaHeight_m * 0.5f);
                Gizmos.matrix = Matrix4x4.TRS(c0, table.rotation, Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(ta.width, taskAreaHeight_m, ta.height));
                Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.9f);
                Gizmos.DrawWireCube(Vector3.zero, new Vector3(ta.width + 2f * agentClearance_m, taskAreaHeight_m, ta.height + 2f * agentClearance_m));
                Gizmos.matrix = Matrix4x4.identity;
            }
            if (layout.showAgent)
            {
                Gizmos.color = new Color(0.93f, 0.4f, 0.4f, 0.8f);
                Vector3 a = StudyLayout.TableToWorld(table, AgentPosition(layout));
                Gizmos.DrawWireCube(a + Vector3.up * 0.35f, new Vector3(0.45f, 0.7f, 0.4f));
            }
        }
    }
}
