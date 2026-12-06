using System;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Mild "alive" movement after the participant picks up THEIR OWN mug or the NEUTRAL mug (experimental trials with the
    /// agent present, wrong picks included). It is not a reaction to the mug: the agent glances around the room - always at
    /// or above eye level, away from the table, every mug, the square, the oval and the participant's hand - with a small
    /// posture, shoulder or hand shift, then returns to his neutral gaze. No change of expression, no speech, no gestures,
    /// no reaching; hands stay in their resting zone. Listens only to the trial's pick (TrialManager.MugPicked).
    ///
    /// Three fixed, deterministic variants; which one plays is chosen by a dedicated System.Random seeded from the
    /// participant number (<see cref="SeedFor"/>), separate from the trial-order and role-assignment RNGs. Timeline (s after
    /// the grab), the same as the agent-mug reaction's: eyes to the glance target at <see cref="eyesDelay_s"/>, head follows
    /// <see cref="headDelay_s"/> later (eased, at most <see cref="maxHeadTurn_deg"/>), body shift eases in and out between
    /// <see cref="bodyIn_s"/> and <see cref="bodyOut_s"/>, gaze returns at <see cref="return_s"/>, done at <see cref="end_s"/>
    /// - before the earliest next cue (about 3.1 s).
    /// </summary>
    [RequireComponent(typeof(AgentIdleBehaviour))]
    public class AgentAmbientMovement : MonoBehaviour
    {
        public enum Variant { glance_left_weight_shift, glance_right_shoulder_adjust, look_up_hand_shift }

        [Header("Timeline (s after the grab)")]
        public float eyesDelay_s = 0.40f;
        public float headDelay_s = 0.15f;
        public float maxHeadTurn_deg = 18f;
        public Vector2 bodyIn_s = new Vector2(0.5f, 1.2f);
        public Vector2 bodyOut_s = new Vector2(1.8f, 2.6f);
        public float return_s = 1.60f;
        public float end_s = 2.90f;
        [Tooltip("Head smoothing on the way back to the neutral gaze (s).")]
        public float returnSmooth_s = 0.30f;
        [Header("Glance targets (agent space from his head, m: x = his right, y = up, z = toward the participant)")]
        [Tooltip("Participant's left = the agent's right (+x).")]
        public Vector3 glanceLeft = new Vector3(0.95f, 0.14f, 1.10f);
        public Vector3 glanceRight = new Vector3(-0.95f, 0.14f, 1.10f);
        public Vector3 lookUp = new Vector3(0.25f, 0.32f, 1.60f);
        [Header("Body (peak)")]
        public Vector2 weightShift_deg = new Vector2(2.0f, 1.5f);   // twist, lean
        public float shoulderAdjust_deg = 3.0f;
        public float shoulderTwist_deg = 1.0f;
        public float fingerFlex = 0.8f;
        public float handShift_m = 0.02f;

        public enum Phase { Idle, Waiting, Glance, Returning }
        public Phase Current { get; private set; } = Phase.Idle;
        public Variant CurrentVariant { get; private set; }
        public long Seed { get; private set; }
        /// <summary>The current glance target (world), for tests.</summary>
        public Vector3 GlanceTarget { get; private set; }

        /// <summary>One finished movement: planned trial id, target role, picked role, picked mug name, variant, session-clock
        /// times (grab, start, return, end), ended_by.</summary>
        public event Action<string, string, string, string, string, double, double, double, double, string> Finished;

        AgentIdleBehaviour m_Idle;
        System.Random m_Rng = new System.Random(1);
        float m_Grab;
        string m_PlannedId = "", m_Target = "", m_Role = "", m_MugName = "", m_EndedBy = "";
        double m_GrabClock, m_StartClock = -1, m_ReturnClock = -1;

        void Awake() => m_Idle = GetComponent<AgentIdleBehaviour>();
        void OnDisable() { if (Current != Phase.Idle) Finish("hidden"); Release(); }

        /// <summary>Dedicated seed from the participant number (SplitMix64 of pid ^ salt).</summary>
        public static long SeedFor(long pid)
        {
            unchecked
            {
                ulong z = (ulong)(pid ^ 0x416D6269656E74L) + 0x9E3779B97F4A7C15UL;   // "Ambient"
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (long)((z ^ (z >> 31)) & long.MaxValue);
            }
        }

        public void SetParticipant(long pid)
        {
            Seed = SeedFor(pid);
            m_Rng = new System.Random((int)(Seed ^ (Seed >> 32)));
        }

        /// <summary>The participant picked up their own or the neutral mug: play one ambient variant (seeded choice).</summary>
        public void Play(string plannedTrialId, string targetRole, string pickedRole, string mugName, double grabClock)
        {
            if (Current != Phase.Idle) Finish("next_pick");
            CurrentVariant = (Variant)m_Rng.Next(3);
            m_PlannedId = plannedTrialId; m_Target = targetRole; m_Role = pickedRole; m_MugName = mugName;
            m_GrabClock = grabClock; m_StartClock = m_ReturnClock = -1;
            m_Grab = Time.time;
            m_CutStart = -1f;
            Current = Phase.Waiting;
        }

        /// <summary>Safety: blend out if still running at the next cue (it ends 2.9 s after the grab, before that).</summary>
        public void Cut(string reason = "cue")
        {
            if (Current == Phase.Idle || m_CutStart >= 0f) return;
            if (Current == Phase.Waiting) { Finish(reason); return; }
            m_EndedBy = reason;
            if (Current == Phase.Glance) BeginReturn();
            m_CutStart = Time.time;   // body shift fades out and the movement ends within cutDuration_s
        }

        [Tooltip("Safety blend-out if still running at the next cue (s).")]
        public float cutDuration_s = 0.4f;
        float m_CutStart = -1f;

        Vector3 Offset => CurrentVariant == Variant.glance_left_weight_shift ? glanceLeft : CurrentVariant == Variant.glance_right_shoulder_adjust ? glanceRight : lookUp;

        void BeginReturn()
        {
            Current = Phase.Returning;
            m_ReturnClock = MonotonicClock.Now;
            m_Idle.overrideActive = false;
            m_Idle.overrideHeadSmooth_s = returnSmooth_s;
        }

        void Update()
        {
            if (Current == Phase.Idle || !m_Idle) return;
            float t = Time.time - m_Grab;
            // Body: eased in, held, eased out (smoothstep), the same in every play of a variant.
            float a = Mathf.Clamp01((t - bodyIn_s.x) / (bodyIn_s.y - bodyIn_s.x)); a = a * a * (3f - 2f * a);
            float b = Mathf.Clamp01((t - bodyOut_s.x) / (bodyOut_s.y - bodyOut_s.x)); b = b * b * (3f - 2f * b);
            float env = a * (1f - b);
            if (m_CutStart >= 0f)
            {
                float c = Mathf.Clamp01((Time.time - m_CutStart) / cutDuration_s); env *= 1f - c * c * (3f - 2f * c);
                if (c >= 1f) { Finish(m_EndedBy); return; }
            }
            switch (CurrentVariant)
            {
                case Variant.glance_left_weight_shift: m_Idle.extraPosture = weightShift_deg * env; break;
                case Variant.glance_right_shoulder_adjust: m_Idle.extraShoulder = shoulderAdjust_deg * env; m_Idle.extraPosture = new Vector2(-shoulderTwist_deg * env, 0f); break;
                case Variant.look_up_hand_shift: m_Idle.extraFinger = fingerFlex * env; m_Idle.extraHandShift = handShift_m * env; break;
            }
            switch (Current)
            {
                case Phase.Waiting:
                    if (t >= eyesDelay_s) { Current = Phase.Glance; m_StartClock = MonotonicClock.Now; GlanceTarget = m_Idle.HeadPosition + transform.rotation * Offset; }
                    break;
                case Phase.Glance:
                    if (t >= return_s) { BeginReturn(); break; }
                    Vector3 head = m_Idle.HeadPosition;
                    GlanceTarget = head + transform.rotation * Offset;
                    m_Idle.overrideActive = true;
                    m_Idle.overrideHeadSmooth_s = 0f;
                    m_Idle.overrideEyeTarget = GlanceTarget;
                    m_Idle.overrideHeadTarget = t >= eyesDelay_s + headDelay_s ? LimitedHeadTarget(GlanceTarget) : m_Idle.NeutralGazePoint;
                    break;
                case Phase.Returning:
                    if (t >= end_s) Finish(string.IsNullOrEmpty(m_EndedBy) ? "completed" : m_EndedBy);
                    break;
            }
        }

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
            m_Idle.extraPosture = Vector2.zero; m_Idle.extraShoulder = 0f; m_Idle.extraFinger = 0f; m_Idle.extraHandShift = 0f;
        }

        void Finish(string endedBy)
        {
            Release();
            var prev = Current;
            Current = Phase.Idle;
            m_EndedBy = "";
            if (prev == Phase.Idle) return;
            Finished?.Invoke(m_PlannedId, m_Target, m_Role, m_MugName, "ambient_" + CurrentVariant, m_GrabClock, m_StartClock, m_ReturnClock, MonotonicClock.Now, endedBy);
        }
    }
}
