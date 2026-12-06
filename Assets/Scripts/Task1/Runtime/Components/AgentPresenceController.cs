using System;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// The virtual agent (Layout 2): seated across the table facing the participant. Virtual humans play a seated
    /// idle with natural gaze, blinks, nods and posture shifts (<see cref="AgentLookAt"/>); the placeholder mannequin
    /// has a scripted breathing/sway idle. The behaviour follows a fixed timetable and never reacts to trial events. Hidden completely when absent.
    /// The agent has no colliders, so it cannot affect contacts.
    /// </summary>
    public class AgentPresenceController : MonoBehaviour
    {
        [SerializeField] GameObject m_AgentRoot;      // chair + body; deactivated when absent
        [Tooltip("Bodies indexed by AgentAvatar: Placeholder, VirtualHumanMale, VirtualHumanFemale. Exactly one is active.")]
        [SerializeField] GameObject[] m_Bodies = new GameObject[3];
        [SerializeField] Transform m_Torso;
        [SerializeField] Transform m_Head;
        [SerializeField] Transform m_GazeTarget;      // participant camera

        [Header("Idle (identical in every trial)")]
        public float breathingRate_hz = 0.22f;
        public float breathingScale = 0.015f;
        public float swayDegrees = 1.2f;
        public float swayRate_hz = 0.09f;
        [Header("Gaze")]
        public float gazeSmoothing = 4f;
        public float maxHeadYaw_deg = 35f;
        public float maxHeadPitch_deg = 25f;

        Vector3 m_TorsoScale;
        Quaternion m_TorsoRotation;
        Quaternion m_HeadRestLocal;
        bool m_Cached;

        public bool Present { get; private set; }
        public AgentAvatar Avatar { get; private set; } = AgentAvatar.Placeholder;

        public GameObject AgentRoot => m_AgentRoot;

        public void ConfigureBodies(GameObject placeholder, GameObject male, GameObject female) => m_Bodies = new[] { placeholder, male, female };

        /// <summary>Shows one agent body; falls back to the placeholder if that virtual human is missing.</summary>
        public void SetAvatar(AgentAvatar avatar)
        {
            int i = (int)avatar;
            if (m_Bodies == null || i >= m_Bodies.Length || !m_Bodies[i]) { avatar = AgentAvatar.Placeholder; i = 0; }
            Avatar = avatar;
            for (int k = 0; k < m_Bodies.Length; k++) if (m_Bodies[k]) m_Bodies[k].SetActive(k == i);
        }

        public void Configure(GameObject root, Transform torso, Transform head, Transform gazeTarget)
        {
            m_AgentRoot = root; m_Torso = torso; m_Head = head; m_GazeTarget = gazeTarget;
        }

        void Cache()
        {
            if (m_Cached) return;
            if (m_Torso) { m_TorsoScale = m_Torso.localScale; m_TorsoRotation = m_Torso.localRotation; }
            if (m_Head) m_HeadRestLocal = m_Head.localRotation;
            m_Cached = true;
        }

        /// <summary>Seats the agent at a table-plane position (chair on the real floor, y = 0 in floor tracking).</summary>
        public void Place(Vector3 positionOnTablePlane, Quaternion facing, float tableHeight) =>
            Place(positionOnTablePlane, facing, tableHeight, positionOnTablePlane);

        /// <summary>
        /// Seats the agent (chair on the real floor, y = 0 in floor tracking) and tells it where the real table's far edge
        /// is, so its forearms rest on the table top.
        /// </summary>
        public void Place(Vector3 positionOnTablePlane, Quaternion facing, float tableHeight, Vector3 farEdgeCentre)
        {
            if (!m_AgentRoot) return;
            m_AgentRoot.transform.SetPositionAndRotation(new Vector3(positionOnTablePlane.x, 0f, positionOnTablePlane.z), facing);
            foreach (var look in m_AgentRoot.GetComponentsInChildren<AgentLookAt>(true))
                look.SetTable(new Vector3(farEdgeCentre.x, tableHeight, farEdgeCentre.z), facing);
            // Re-seat and bring the eyes to the participant's eye height after every placement.
            foreach (var a in m_AgentRoot.GetComponentsInChildren<SeatedAvatarAligner>(true)) a.Realign();
        }

        /// <summary>A trial is ready (hand rested, before the cue): the agent eases into its fixed response-window state.</summary>
        public void RestartIdle() => ForEachIdle(i => i.EnterReady());

        /// <summary>Cue onset: the agent's fixed, identical response-window segment starts.</summary>
        public void CueOnset() { CutReaction("cue"); ForEachIdle(i => i.CueOnset()); }

        /// <summary>The trial ended: the agent's free idle behaviour resumes (re-seeded for the next trial).</summary>
        public void TrialEnded() => ForEachIdle(i => i.ExitWindow());

        /// <summary>Participant number, part of the seed of the agent's free behaviour (reproducible per participant).</summary>
        public void SetParticipant(long pid)
        {
            if (!m_AgentRoot) return;
            foreach (var i in m_AgentRoot.GetComponentsInChildren<AgentIdleBehaviour>(true)) i.SetParticipant(pid);
            foreach (var a in m_AgentRoot.GetComponentsInChildren<AgentAmbientMovement>(true)) a.SetParticipant(pid);
        }

        /// <summary>A finished reaction to a pick of the agent's mug (forwarded from AgentMugReaction, for the agent event log).</summary>
        public event Action<string, string, string, double, double, double, double, double, string> ReactionFinished;
        bool m_ReactionHooked;

        /// <summary>The participant picked up the agent's mug in an experimental trial with the agent present: react.</summary>
        public void ReactToPick(Transform mug, string plannedTrialId, string targetRole, string mugName, double grabClock)
        {
            if (!Present || !m_AgentRoot) return;
            HookReactions();
            foreach (var r in m_AgentRoot.GetComponentsInChildren<AgentMugReaction>()) r.React(mug, plannedTrialId, targetRole, mugName, grabClock);
        }

        /// <summary>Safety: a reaction still running at the next cue blends out (should not happen: it ends 2.9 s after the grab).</summary>
        public void CutReaction(string reason = "next_trial")
        {
            if (!m_AgentRoot) return;
            foreach (var r in m_AgentRoot.GetComponentsInChildren<AgentMugReaction>()) r.Cut(reason);
            foreach (var a in m_AgentRoot.GetComponentsInChildren<AgentAmbientMovement>()) a.Cut(reason);
        }

        /// <summary>The participant picked up their own or the neutral mug (agent present): mild ambient movement.</summary>
        public void AmbientOnPick(string plannedTrialId, string targetRole, string pickedRole, string mugName, double grabClock)
        {
            if (!Present || !m_AgentRoot) return;
            HookReactions();
            foreach (var a in m_AgentRoot.GetComponentsInChildren<AgentAmbientMovement>()) a.Play(plannedTrialId, targetRole, pickedRole, mugName, grabClock);
        }

        /// <summary>Any agent behaviour after a pick finished: reaction to his mug or ambient movement (for the agent event log).</summary>
        public event Action<string, string, string, string, string, double, double, double, double, double, string> BehaviourFinished;

        void HookReactions()
        {
            if (m_ReactionHooked || !m_AgentRoot) return;
            foreach (var r in m_AgentRoot.GetComponentsInChildren<AgentMugReaction>(true))
                r.Finished += (a, b, c, d, e, f, g, h, i) =>
                {
                    ReactionFinished?.Invoke(a, b, c, d, e, f, g, h, i);
                    BehaviourFinished?.Invoke(a, b, "AgentOwned", c, "agent_mug_reaction", d, e, f, g, h, i);
                };
            foreach (var m in m_AgentRoot.GetComponentsInChildren<AgentAmbientMovement>(true))
                m.Finished += (plan, target, role, name, type, grab, start, ret, end, endedBy) =>
                    BehaviourFinished?.Invoke(plan, target, role, name, type, grab, start, -1, ret, end, endedBy);
            m_ReactionHooked = true;
        }

        /// <summary>A block of trials starts / ends: the agent holds its calm neutral state for the whole block.</summary>
        public void BeginBlock() => ForEachIdle(i => i.BeginBlock());
        public void EndBlock() => ForEachIdle(i => i.EndBlock());

        /// <summary>Where the agent's hands rest (on the table beyond the task area, or in the lap).</summary>
        public void SetHandRest(bool onTable, float inset)
        {
            if (!m_AgentRoot) return;
            foreach (var i in m_AgentRoot.GetComponentsInChildren<AgentIdleBehaviour>(true)) i.SetHandRest(onTable, inset);
        }

        void ForEachIdle(System.Action<AgentIdleBehaviour> a)
        {
            if (!Present || !m_AgentRoot) return;
            foreach (var i in m_AgentRoot.GetComponentsInChildren<AgentIdleBehaviour>()) a(i);
        }

        /// <summary>Name of the layer the agent and its chair are on: no physics with anything, excluded from every interactor.</summary>
        public const string AgentLayerName = "Agent";
        bool m_LayerDone;

        /// <summary>
        /// Puts the agent (body and chair) on the Agent layer, which ignores physics with every layer and is removed from
        /// every interactor's raycast / physics masks, so the agent can never block, intercept or touch an interaction or a
        /// mug. (The agent also has no colliders.)
        /// </summary>
        public void IsolateFromInteraction()
        {
            if (m_LayerDone || !m_AgentRoot) return;
            int layer = LayerMask.NameToLayer(AgentLayerName);
            if (layer < 0) { Debug.LogWarning("[Task1] Layer 'Agent' is missing (Project Settings > Tags and Layers)."); return; }
            foreach (var t in m_AgentRoot.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(layer, i, true);
            int bit = 1 << layer;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var type = mb.GetType();
                if (type.Namespace == null || !type.Namespace.StartsWith("UnityEngine.XR.Interaction")) continue;
                foreach (var prop in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                {
                    if (prop.PropertyType != typeof(LayerMask) || !prop.CanRead || !prop.CanWrite) continue;
                    string n = prop.Name.ToLowerInvariant();
                    if (!n.Contains("mask")) continue;
                    try { var m = (LayerMask)prop.GetValue(mb); if ((m.value & bit) != 0) prop.SetValue(mb, (LayerMask)(m.value & ~bit)); } catch { }
                }
            }
            m_LayerDone = true;
        }

        /// <summary>True if the agent layer is excluded from all interactor masks and from physics (for tests).</summary>
        public static bool AgentLayerIsolated(out string detail)
        {
            int layer = LayerMask.NameToLayer(AgentLayerName);
            if (layer < 0) { detail = "layer missing"; return false; }
            int bit = 1 << layer; var bad = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 32; i++) if (!Physics.GetIgnoreLayerCollision(layer, i)) bad.Add("physics with layer " + i);
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var type = mb.GetType();
                if (type.Namespace == null || !type.Namespace.StartsWith("UnityEngine.XR.Interaction")) continue;
                foreach (var prop in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                    if (prop.PropertyType == typeof(LayerMask) && prop.CanRead && prop.Name.ToLowerInvariant().Contains("mask"))
                        try { if ((((LayerMask)prop.GetValue(mb)).value & bit) != 0) bad.Add(type.Name + "." + prop.Name); } catch { }
            }
            detail = bad.Count == 0 ? "ok" : string.Join(", ", bad);
            return bad.Count == 0;
        }

        public void SetPresent(bool present)
        {
            IsolateFromInteraction();
            Present = present;
            if (m_AgentRoot) m_AgentRoot.SetActive(present);
        }

        void LateUpdate()
        {
            // The scripted idle/gaze below is for the placeholder mannequin; virtual humans use their seated idle
            // animation and AgentLookAt (Animator IK) instead.
            if (!Present || !m_AgentRoot || Avatar != AgentAvatar.Placeholder) return;
            Cache();
            float t = Time.time;
            if (m_Torso)
            {
                float b = Mathf.Sin(t * Mathf.PI * 2f * breathingRate_hz);
                m_Torso.localScale = Vector3.Scale(m_TorsoScale, new Vector3(1f + b * breathingScale * 0.5f, 1f + b * breathingScale, 1f + b * breathingScale));
                m_Torso.localRotation = m_TorsoRotation * Quaternion.Euler(0f, 0f, Mathf.Sin(t * Mathf.PI * 2f * swayRate_hz) * swayDegrees);
            }
            if (m_Head)
            {
                Quaternion target = m_Head.parent ? m_Head.parent.rotation * m_HeadRestLocal : m_HeadRestLocal;
                var cam = m_GazeTarget ? m_GazeTarget : (Camera.main ? Camera.main.transform : null);
                if (cam)
                {
                    Vector3 local = m_AgentRoot.transform.InverseTransformDirection(cam.position - m_Head.position);
                    float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -maxHeadYaw_deg, maxHeadYaw_deg);
                    float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -maxHeadPitch_deg, maxHeadPitch_deg);
                    target = m_AgentRoot.transform.rotation * Quaternion.Euler(pitch, yaw, 0f);
                }
                m_Head.rotation = Quaternion.Slerp(m_Head.rotation, target, 1f - Mathf.Exp(-gazeSmoothing * Time.deltaTime));
            }
        }
    }
}
