using System;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Deliberate manipulation (approved): the agent's reaction when the participant picks up the AGENT'S mug in an
    /// experimental trial with the agent present. It only listens to the trial's pick (the grab that defines
    /// current_mug); it never runs before that grab and never changes what the trial measures.
    ///
    /// Fixed, deterministic timeline (seconds after the grab): eyes to the mug at <see cref="eyesDelay_s"/>, the head
    /// follows <see cref="headDelay_s"/> later with a modest turn (at most <see cref="maxHeadTurn_deg"/> from the neutral
    /// gaze); the gaze follows the mug with a lag of <see cref="followLag_s"/>; at <see cref="lookUp_s"/> a look at the
    /// participant's face for <see cref="lookUpDuration_s"/> with a slight brow raise; then an eased return to the
    /// neutral block state over <see cref="returnDuration_s"/> - complete 2.9 s after the grab, before the earliest next
    /// cue (carry + 0.3 s confirmation + 1 s pause + 0.5 s hand rest + 0.8 s foreperiod = about 3.1 s), so it plays the
    /// same way every time and every cue starts from the same state. Only if it were still running at the next cue would
    /// it blend out (<see cref="cutReturnDuration_s"/>, logged as ended_by = cue).
    /// No speech, mouth movement, gestures or reaching; hands and body do not move.
    /// </summary>
    [RequireComponent(typeof(AgentIdleBehaviour))]
    public class AgentMugReaction : MonoBehaviour
    {
        [Header("Timeline (s after the grab)")]
        public float eyesDelay_s = 0.40f;
        public float headDelay_s = 0.15f;
        public float followLag_s = 0.30f;
        [Tooltip("Head turn limit from the neutral gaze while looking at the mug (deg); the eyes cover the rest.")]
        public float maxHeadTurn_deg = 25f;
        public float lookUp_s = 1.20f;
        public float lookUpDuration_s = 1.00f;
        public float returnDuration_s = 0.70f;
        [Tooltip("Safety only: if a reaction were still running at the next cue it blends out this fast. With the timeline above it ends 2.9 s after the grab, before the earliest next cue (about 3.1 s).")]
        public float cutReturnDuration_s = 0.40f;
        [Header("Expression during the look at the participant (blend shape weight added, 0-1)")]
        public float browInner = 0.14f, browOuter = 0.10f;
        public float browIn_s = 0.30f, browOut_s = 0.50f;

        public enum Phase { Idle, Waiting, Mug, Participant, Returning }
        public Phase Current { get; private set; } = Phase.Idle;
        public string PhaseName => Current.ToString();

        /// <summary>One finished reaction: planned trial id, target role, picked mug name, session-clock times, ended_by.</summary>
        public event Action<string, string, string, double, double, double, double, double, string> Finished;

        AgentIdleBehaviour m_Idle;
        Transform m_Mug, m_Participant;
        float m_Grab;                       // Time.time of the grab (animation clock)
        Vector3 m_MugSmoothed;
        float m_ReturnStart, m_ReturnDuration;
        float m_BrowStart;                   // brow fade-out start
        string m_PlannedId = "", m_Target = "", m_MugName = "", m_EndedBy = "";
        double m_GrabClock, m_StartClock = -1, m_LookUpClock = -1, m_ReturnClock = -1;

        void Awake() => m_Idle = GetComponent<AgentIdleBehaviour>();

        void OnDisable() { if (Current != Phase.Idle) Finish("hidden"); Release(); }

        /// <summary>The participant picked up the agent's mug (the trial's pick). Starts the fixed reaction.</summary>
        public void React(Transform mug, string plannedTrialId, string targetRole, string mugName, double grabClock)
        {
            if (Current != Phase.Idle) Finish("next_pick");
            m_Mug = mug; m_PlannedId = plannedTrialId; m_Target = targetRole; m_MugName = mugName;
            m_GrabClock = grabClock; m_StartClock = m_LookUpClock = m_ReturnClock = -1;
            m_Grab = Time.time;
            m_Participant = Camera.main ? Camera.main.transform : null;
            Current = Phase.Waiting;
        }

        /// <summary>The next trial is getting ready (or the agent is hidden): blend out quickly if still reacting.</summary>
        public void Cut(string reason = "next_trial")
        {
            if (Current == Phase.Idle || Current == Phase.Returning) return;
            if (Current == Phase.Waiting) { Finish(reason); return; }
            BeginReturn(cutReturnDuration_s, reason);
        }

        void BeginReturn(float duration, string endedBy)
        {
            Current = Phase.Returning;
            m_EndedBy = endedBy;
            m_ReturnStart = Time.time; m_ReturnDuration = duration;
            m_ReturnClock = MonotonicClock.Now;
            m_BrowStart = Time.time;
            m_Idle.overrideActive = false;
            m_Idle.overrideHeadSmooth_s = duration / 3f;   // critically damped: ~95 % of the way in 3 smoothing times
        }

        void Update()
        {
            if (Current == Phase.Idle || !m_Idle) return;
            float t = Time.time - m_Grab;
            switch (Current)
            {
                case Phase.Waiting:
                    if (t >= eyesDelay_s && m_Mug)
                    {
                        Current = Phase.Mug; m_StartClock = MonotonicClock.Now;
                        m_MugSmoothed = m_Mug.position;
                    }
                    break;
                case Phase.Mug:
                    if (t >= lookUp_s) { Current = Phase.Participant; m_LookUpClock = MonotonicClock.Now; m_BrowStart = Time.time; break; }
                    if (m_Mug) m_MugSmoothed = Vector3.Lerp(m_MugSmoothed, m_Mug.position, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.05f, followLag_s)));
                    m_Idle.overrideActive = true;
                    m_Idle.overrideHeadSmooth_s = 0f;
                    m_Idle.overrideEyeTarget = m_MugSmoothed;
                    m_Idle.overrideHeadTarget = t >= eyesDelay_s + headDelay_s ? LimitedHeadTarget(m_MugSmoothed) : m_Idle.NeutralGazePoint;
                    break;
                case Phase.Participant:
                    if (t >= lookUp_s + lookUpDuration_s) { BeginReturn(returnDuration_s, "completed"); break; }
                    var p = m_Participant ? m_Participant.position : m_Idle.NeutralGazePoint;
                    m_Idle.overrideActive = true;
                    m_Idle.overrideEyeTarget = p; m_Idle.overrideHeadTarget = p;
                    float a = Mathf.Clamp01((Time.time - m_BrowStart) / browIn_s); a = a * a * (3f - 2f * a);
                    m_Idle.extraBrowInner = browInner * a; m_Idle.extraBrowOuter = browOuter * a;
                    break;
                case Phase.Returning:
                    float b = 1f - Mathf.Clamp01((Time.time - m_BrowStart) / browOut_s); b = b * b * (3f - 2f * b);
                    m_Idle.extraBrowInner = Mathf.Min(m_Idle.extraBrowInner, browInner * b);
                    m_Idle.extraBrowOuter = Mathf.Min(m_Idle.extraBrowOuter, browOuter * b);
                    if (Time.time - m_ReturnStart >= m_ReturnDuration) Finish(m_EndedBy);
                    break;
            }
        }

        /// <summary>Point toward the mug, but with the head turned at most maxHeadTurn_deg from the neutral gaze.</summary>
        Vector3 LimitedHeadTarget(Vector3 target)
        {
            Vector3 head = m_Idle.HeadPosition;
            Vector3 neutral = (m_Idle.NeutralGazePoint - head).normalized;
            Vector3 want = (target - head).normalized;
            return head + Vector3.RotateTowards(neutral, want, maxHeadTurn_deg * Mathf.Deg2Rad, 0f) * 1.5f;
        }

        void Release()
        {
            if (!m_Idle) return;
            m_Idle.overrideActive = false;
            m_Idle.overrideHeadSmooth_s = 0f;
            m_Idle.extraBrowInner = m_Idle.extraBrowOuter = 0f;
        }

        void Finish(string endedBy)
        {
            Release();
            var prev = Current;
            Current = Phase.Idle;
            if (prev == Phase.Idle) return;
            Finished?.Invoke(m_PlannedId, m_Target, m_MugName, m_GrabClock, m_StartClock, m_LookUpClock, m_ReturnClock, MonotonicClock.Now, endedBy);
        }
    }
}
