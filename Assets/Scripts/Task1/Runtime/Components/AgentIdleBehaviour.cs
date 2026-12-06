using System;
using System.Collections.Generic;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Natural, calm seated idle behaviour of the virtual agent (Alex), with strict experimental control.
    ///
    /// <para><b>Free behaviour</b> (instruction pages, ownership briefing, Quick check, breaks): gaze cycles between the
    /// participant's face, a neutral spot in the middle distance, the agent's own hands and brief side glances (shares of
    /// time and hold lengths are settings); eyes lead with fast saccades and the head follows with eased, speed-limited
    /// turns; irregular blinks; breathing; slow posture shifts; small, rare finger movements. It never looks at a mug, the
    /// square, the oval or the participant's hands.</para>
    ///
    /// <para><b>During a block of trials</b> (<see cref="BeginBlock"/> .. <see cref="EndBlock"/>) the agent holds one calm,
    /// neutral state - soft gaze at the neutral middle-distance spot, neutral posture, still fingers, the seated idle clip
    /// held at a fixed frame - and does not react to anything between trials. From each cue (<see cref="CueOnset"/>) to the
    /// trial's end (<see cref="ExitWindow"/>) it plays the same scripted segment in every trial: breathing from phase 0 and
    /// blinks at fixed times after the cue. Nothing depends on the target role, the chosen mug, the slot, the condition or
    /// what the participant does.</para>
    ///
    /// <para><b>Tempo</b> (<see cref="tempo"/>, default 1.4): multiplies the durations of the slow, voluntary motions -
    /// head-turn smoothing, gaze hold lengths, posture-shift interval and duration, finger movements, the clip crossfade and
    /// the interval between micro-saccades. Saccades and blinks themselves stay fast (physiological).</para>
    ///
    /// <para><b>Randomness</b> (free behaviour only): one System.Random seeded with
    /// <c>Hash(seed, participant number, number of finished trials)</c> when the agent appears and when a block ends, so
    /// it is reproducible per participant. Blocks have no randomness.</para>
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class AgentIdleBehaviour : MonoBehaviour
    {
        public enum Mode { Free, Ready, Window }
        public enum Gaze { Participant, MiddleDistance, OwnHands, SideGlance, Neutral }

        [Tooltip("Participant's head; empty = main camera.")]
        public Transform participantHead;
        public int seed = 7031;

        [Header("Tempo: multiplies the durations of slow motions (1 = old pace). Saccades and blinks stay fast.")]
        [Range(1f, 1.5f)] public float tempo = 1.4f;

        [Header("Free gaze: share of time and hold lengths (s, before tempo)")]
        public float participantShare = 0.35f;
        public Vector2 participantLook_s = new Vector2(1.45f, 3.6f);
        public float middleDistanceShare = 0.30f;
        public Vector2 middleDistanceLook_s = new Vector2(1.45f, 3.6f);
        public float ownHandsShare = 0.20f;
        public Vector2 ownHandsLook_s = new Vector2(1.45f, 2.85f);
        public float sideGlanceShare = 0.15f;
        public Vector2 sideGlanceLook_s = new Vector2(0.72f, 1.3f);

        [Header("Head and eyes")]
        [Range(0f, 1f)] public float headWeight = 0.7f;
        [Range(0f, 1f)] public float bodyWeight = 0.1f;
        [Tooltip("Head-turn limit (Animator look-at clamp; higher = tighter).")]
        [Range(0f, 1f)] public float clampWeight = 0.6f;
        [Tooltip("Head-turn smoothing time (s, before tempo): eased start and stop (critically damped).")]
        public float headTurnSmooth_s = 0.25f;
        [Tooltip("Head-turn speed limit (deg/s).")]
        public float maxHeadSpeed_degps = 75f;
        [Tooltip("Eye saccade speed (1/s): fast, not affected by tempo.")]
        public float eyeFollow = 45f;
        public float maxEyeAngle_deg = 22f;
        public float microSaccade_deg = 0.7f;
        [Tooltip("Interval between micro-saccades (s, before tempo).")]
        public Vector2 microSaccadeInterval_s = new Vector2(0.43f, 1.15f);
        [Tooltip("Neutral middle-distance spot in the agent's space from its head (x right, y up, z toward the participant): used during blocks.")]
        public Vector3 neutralSpot = new Vector3(-0.4f, 0f, 1.8f);

        [Header("Blinks (free: irregular; trials: fixed times after the cue). Fast, not affected by tempo.")]
        public Vector2 blinkInterval_s = new Vector2(3.5f, 6f);
        public float blinkDuration_s = 0.13f;
        public float[] windowBlinks_s = { 0.9f, 3.6f };
        public float windowBlinkRepeat_s = 3.9f;

        [Header("Neutral state inside a block: subtly alive. After every cue the same script plays (identical in every trial).")]
        [Tooltip("Small eye movements (s after the cue, then repeating every windowSaccadeRepeat_s): times and offsets (deg, x right / y up) around the neutral spot.")]
        public float[] windowSaccadeTimes_s = { 0.5f, 1.3f, 2.2f, 3.0f };
        public Vector2[] windowSaccadeOffsets_deg = { new Vector2(0.5f, 0.2f), new Vector2(-0.4f, -0.1f), new Vector2(0.3f, -0.25f), Vector2.zero };
        public float windowSaccadeRepeat_s = 3.4f;
        [Tooltip("Very slow head drift around the neutral spot (deg), zero at every cue.")]
        public float drift_deg = 1.0f;
        public float driftYawPeriod_s = 6f, driftPitchPeriod_s = 4.5f;
        [Tooltip("Between trials (before the hand rests): a blink every ... s.")]
        public float betweenTrialBlinkInterval_s = 4.2f;
        [Tooltip("Once the hand rests on the oval, drift and eye offsets ease to zero and breathing to its rest point in this time, so every cue starts from the same state (min foreperiod 0.8 s).")]
        public float baselineEase_s = 0.6f;

        [Header("Body (durations before tempo)")]
        public float breathing_deg = 0.7f, breathingRate_hz = 0.22f;
        public Vector2 postureInterval_s = new Vector2(11f, 28.5f);
        public Vector2 postureShiftDuration_s = new Vector2(1.1f, 2.15f);
        public float postureShift_deg = 2f;
        public Vector2 fingerInterval_s = new Vector2(8f, 20f);
        public float fingerFlexDuration_s = 1.2f;
        public float fingerFlex_deg = 7f;
        [Tooltip("Seated idle clip crossfade when a block starts (s, before tempo).")]
        public float clipBlend_s = 0.43f;
        [Tooltip("During blocks the seated idle clip is held at this time (s), so the base pose is the same in every trial.")]
        public float windowClipTime_s = 0.5f;

        [Header("Resting expression (blend shape weights 0-100)")]
        public float smile = 12f, cheekRaise = 6f, browRaiseInner = 4f, eyeSquint = 4f;

        [Header("Hands rest on the table top beyond the task area (set by the layout), feet on the floor")]
        public float handSpread_m = 0.16f, handAboveTable_m = 0.03f;
        [Range(0f, 1f)] public float handWeight = 1f;
        public bool plantFeet = true;
        public float ankleHeight_m = 0.08f;
        [Range(0f, 1f)] public float footWeight = 1f;

        // ------------------------------------------------------------------ reaction hook (AgentMugReaction)
        /// <summary>While true, <see cref="overrideEyeTarget"/> / <see cref="overrideHeadTarget"/> replace the gaze targets
        /// (set only by AgentMugReaction, after a pick of the agent's mug).</summary>
        [NonSerialized] public bool overrideActive;
        [NonSerialized] public Vector3 overrideEyeTarget, overrideHeadTarget;
        /// <summary>Head smoothing time while the override is active or returning (s); 0 = the normal tempo.</summary>
        [NonSerialized] public float overrideHeadSmooth_s;
        /// <summary>Extra brow raise (0-1) on top of the resting expression.</summary>
        [NonSerialized] public float extraBrowInner, extraBrowOuter;
        /// <summary>Extra posture (deg: x = twist, y = lean), shoulder lift (deg), finger flex (0-1) and hand shift (m, sideways within
        /// the resting zone) - set only by AgentAmbientMovement.</summary>
        [NonSerialized] public Vector2 extraPosture;
        [NonSerialized] public float extraShoulder, extraFinger, extraHandShift;
        public Vector3 HeadPosition => HeadPos;
        /// <summary>The neutral middle-distance gaze point (used by the reaction to limit the head turn).</summary>
        public Vector3 NeutralGazePoint => HeadPos + transform.rotation * neutralSpot;

        // ------------------------------------------------------------------ state
        Animator m_Animator;
        System.Random m_Rng = new System.Random(7031);
        Transform m_Head, m_Chest, m_LShoulder, m_RShoulder, m_LEye, m_REye, m_LKnee, m_RKnee;
        Vector3 m_LEyeFwd, m_REyeFwd;
        readonly List<Transform> m_Fingers = new List<Transform>();
        readonly List<(SkinnedMeshRenderer smr, int i)> m_Blink = new List<(SkinnedMeshRenderer, int)>();
        readonly List<(SkinnedMeshRenderer smr, int i, float w)> m_Expr = new List<(SkinnedMeshRenderer, int, float)>();
        readonly List<(SkinnedMeshRenderer smr, int i, float w, bool inner)> m_Brows = new List<(SkinnedMeshRenderer, int, float, bool)>();

        Mode m_Mode = Mode.Free;
        bool m_InBlock;
        Gaze m_Gaze = Gaze.Participant;
        Vector3 m_GazeOffset;
        float m_GazeEnd, m_GazeStart;
        Vector3 m_HeadDir, m_EyeLook, m_Micro, m_MicroTarget;
        float m_HeadVel;
        float m_NextMicro;
        bool m_HasLook;
        float m_NextBlink, m_BlinkStart = -10f;
        float m_PostureNext, m_PostureFrom_t, m_PostureDur = 1f; Vector2 m_PostureFrom, m_PostureTarget, m_Posture;
        float m_FingerNext, m_FingerStart = -10f; int m_FingerIndex;
        float m_ReadyTime, m_CueTime;
        float m_BreathEnvelope = 1f;
        float m_NeutralClock;           // time base of the alive neutral loop between trials (continues the last cue's script)
        bool m_PreCue; float m_PreCueTime;
        bool m_ClipHeld;
        long m_Pid;
        int m_TrialsDone;
        bool m_HasTable, m_HandsOnTable = true; Vector3 m_FarEdge; Quaternion m_Facing = Quaternion.identity; float m_HandInset = 0.05f;
        float m_HandW, m_FootW;

        public Mode CurrentMode => m_Mode;
        public bool InBlock => m_InBlock;
        public Gaze CurrentGaze => m_Mode == Mode.Free ? m_Gaze : Gaze.Neutral;
        public float BlinkWeight { get; private set; }
        public float TimeSinceCue => m_Mode == Mode.Window ? Time.time - m_CueTime : -1f;
        public bool LookingAtParticipant => CurrentGaze == Gaze.Participant;
        public bool HandsOnTable => m_HandsOnTable;
        public int BlinkShapes => m_Blink.Count;
        public int ExpressionShapes => m_Expr.Count;
        /// <summary>Current head direction (unit): eased, speed-limited. For tests.</summary>
        public Vector3 HeadDirection => m_HeadDir;
        /// <summary>Raised for every behaviour event (gaze change, blink, posture shift, finger), for logs and tests.</summary>
        public event Action<string> BehaviourEvent;

        // ------------------------------------------------------------------ setup
        void Awake()
        {
            m_Animator = GetComponent<Animator>();
            m_Head = Bone(HumanBodyBones.Head);
            m_Chest = Bone(HumanBodyBones.Chest) ?? Bone(HumanBodyBones.Spine);
            m_LShoulder = Bone(HumanBodyBones.LeftShoulder); m_RShoulder = Bone(HumanBodyBones.RightShoulder);
            m_LKnee = Bone(HumanBodyBones.LeftLowerLeg); m_RKnee = Bone(HumanBodyBones.RightLowerLeg);
            foreach (var b in new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal })
                if (Bone(b)) m_Fingers.Add(Bone(b));
            if (m_Head) { m_LEye = FindChild(m_Head, "L_Eye"); m_REye = FindChild(m_Head, "R_Eye"); }
            // Bind pose: the eyes look along the model's forward (eyes are deliberately not humanoid-mapped).
            if (m_LEye) m_LEyeFwd = Quaternion.Inverse(m_LEye.rotation) * transform.forward;
            if (m_REye) m_REyeFwd = Quaternion.Inverse(m_REye.rotation) * transform.forward;
            var expr = new Dictionary<string, float>
            {
                { "Mouth_Smile_L", smile }, { "Mouth_Smile_R", smile }, { "Cheek_Raise_L", cheekRaise }, { "Cheek_Raise_R", cheekRaise },
                { "Brow_Raise_Inner_L", browRaiseInner }, { "Brow_Raise_Inner_R", browRaiseInner }, { "Eye_Squint_L", eyeSquint }, { "Eye_Squint_R", eyeSquint },
            };
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (!mesh) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string n = mesh.GetBlendShapeName(i);
                    if (n.IndexOf("Blink", StringComparison.OrdinalIgnoreCase) >= 0) m_Blink.Add((smr, i));
                    else if (n.StartsWith("Brow_Raise_Inner") || n.StartsWith("Brow_Raise_Outer"))
                        m_Brows.Add((smr, i, expr.TryGetValue(n, out float bw) ? bw : 0f, n.StartsWith("Brow_Raise_Inner")));
                    else if (expr.TryGetValue(n, out float w)) m_Expr.Add((smr, i, w));
                }
            }
        }

        Transform Bone(HumanBodyBones b) => m_Animator && m_Animator.isHuman ? m_Animator.GetBoneTransform(b) : null;

        void OnEnable()
        {
            m_HasLook = false; m_HandW = 0f; m_FootW = 0f;
            m_Mode = Mode.Free; m_InBlock = false; m_ClipHeld = false;
            if (m_Animator) m_Animator.speed = 1f;
            Reseed();
        }

        /// <summary>Participant number: part of the free behaviour's seed (reproducible per participant).</summary>
        public void SetParticipant(long pid) { m_Pid = pid; m_TrialsDone = 0; Reseed(); }

        /// <summary>The real table's far edge (centre, on the table top) and the agent's facing.</summary>
        public void SetTable(Vector3 farEdgeCentreOnTop, Quaternion facing) { m_FarEdge = farEdgeCentreOnTop; m_Facing = facing; m_HasTable = true; }

        /// <summary>
        /// Where the hands rest: on the table top <paramref name="insetFromFarEdge_m"/> inside the far edge (always beyond the
        /// protected task area; chosen by the layout), or - if the table is too shallow for that - in the lap (no hand IK).
        /// </summary>
        public void SetHandRest(bool onTable, float insetFromFarEdge_m) { m_HandsOnTable = onTable; m_HandInset = Mathf.Max(0f, insetFromFarEdge_m); }

        void Reseed()
        {
            unchecked
            {
                long h = seed * 1000003L ^ m_Pid * 7919L ^ m_TrialsDone * 104729L;
                m_Rng = new System.Random((int)(h ^ (h >> 32)));
            }
            float now = Time.time;
            m_GazeEnd = now;
            m_NextBlink = now + Range(blinkInterval_s);
            m_PostureNext = now + Range(postureInterval_s) * tempo * 0.5f;
            m_FingerNext = now + Range(fingerInterval_s) * tempo;
        }

        // ------------------------------------------------------------------ blocks and trials
        /// <summary>A block of trials starts: the agent eases into its calm neutral state and holds it until <see cref="EndBlock"/>.</summary>
        public void BeginBlock()
        {
            m_InBlock = true;
            EnterReady();
            m_NeutralClock = Time.time; m_PreCue = false;
            Emit("block-start");
        }

        /// <summary>The block ended: free behaviour resumes (re-seeded).</summary>
        public void EndBlock()
        {
            if (!m_InBlock) return;
            m_InBlock = false;
            m_Mode = Mode.Free;
            m_ClipHeld = false;
            if (m_Animator) m_Animator.speed = 1f;
            Reseed();
            Emit("block-end");
        }

        /// <summary>Neutral state (before a cue). Called at block start; repeated calls during a block change nothing.</summary>
        public void EnterReady()
        {
            // Inside a block: the hand now rests on the oval - ease drift, eye offsets and breathing to the cue baseline.
            if (m_Mode == Mode.Ready && m_InBlock) { if (!m_PreCue) { m_PreCue = true; m_PreCueTime = Time.time; } return; }
            if (m_Mode != Mode.Free) return;
            m_Mode = Mode.Ready;
            m_ReadyTime = Time.time;
            if (m_Animator && m_Animator.isActiveAndEnabled)
            {
                // Ease the seated idle clip to a fixed time, then hold it (see Update), so the base pose is identical.
                m_Animator.speed = 1f;
                m_ClipHeld = false;
                m_Animator.CrossFadeInFixedTime(m_Animator.GetCurrentAnimatorStateInfo(0).shortNameHash, clipBlend_s * tempo, 0, windowClipTime_s);
            }
            Emit("ready");
        }

        /// <summary>Cue onset: the fixed, identical segment starts (all times below are relative to this moment).</summary>
        public void CueOnset()
        {
            if (m_Mode == Mode.Free) EnterReady();
            m_Mode = Mode.Window;
            m_CueTime = Time.time;
            m_PreCue = false;
            Emit("cue");
        }

        /// <summary>The trial ended: inside a block the agent returns to the neutral state; outside one, free behaviour resumes.</summary>
        public void ExitWindow()
        {
            if (m_Mode == Mode.Free) return;
            m_TrialsDone++;
            // Continue the same script's clock between trials (no jump in breathing, drift or eye offsets).
            if (m_InBlock) { m_Mode = Mode.Ready; m_NeutralClock = m_CueTime; m_PreCue = false; Emit("trial-end"); return; }
            m_Mode = Mode.Free;
            m_ClipHeld = false;
            if (m_Animator) m_Animator.speed = 1f;
            Reseed();
            Emit("trial-end");
        }

        // ------------------------------------------------------------------ helpers
        float Range(Vector2 r) => Mathf.Lerp(r.x, r.y, (float)m_Rng.NextDouble());
        float Range(float a, float b) => Mathf.Lerp(a, b, (float)m_Rng.NextDouble());
        static float Mean(Vector2 r) => Mathf.Max(0.1f, (r.x + r.y) * 0.5f);
        void Emit(string e) => BehaviourEvent?.Invoke(e);
        Transform Participant => participantHead ? participantHead : (Camera.main ? Camera.main.transform : null);
        Vector3 HeadPos => m_Head ? m_Head.position : transform.position + Vector3.up * 1.2f;
        Vector3 HandsCentre => m_FarEdge + m_Facing * Vector3.forward * m_HandInset + Vector3.up * handAboveTable_m;
        bool HandsIK => m_HasTable && m_HandsOnTable;

        void NextFreeGaze(float now)
        {
            // Shares are shares of TIME: a look type is picked with probability share / mean hold length.
            float wP = participantShare / Mean(participantLook_s), wM = middleDistanceShare / Mean(middleDistanceLook_s);
            float wH = (HandsIK ? ownHandsShare : 0f) / Mean(ownHandsLook_s), wS = sideGlanceShare / Mean(sideGlanceLook_s);
            double p = m_Rng.NextDouble() * (wP + wM + wH + wS);
            m_Gaze = p < wP ? Gaze.Participant : p < wP + wM ? Gaze.MiddleDistance : p < wP + wM + wH ? Gaze.OwnHands : Gaze.SideGlance;
            float side = m_Rng.NextDouble() < 0.5 ? -1f : 1f;
            Vector2 len = participantLook_s;
            switch (m_Gaze)
            {
                case Gaze.MiddleDistance: m_GazeOffset = new Vector3(side * Range(0.3f, 0.6f), Range(-0.05f, 0.06f), Range(1.6f, 2.2f)); len = middleDistanceLook_s; break;
                case Gaze.SideGlance: m_GazeOffset = new Vector3(side * Range(1.0f, 1.4f), Range(0f, 0.1f), Range(0.6f, 1.0f)); len = sideGlanceLook_s; break;
                case Gaze.OwnHands: len = ownHandsLook_s; break;
            }
            m_GazeStart = now;
            m_GazeEnd = now + Range(len) * tempo;
            // Blinks often come with gaze shifts; such a blink replaces the next scheduled one.
            if (m_Rng.NextDouble() < 0.3 && now - m_BlinkStart > 1.5f) { Blink(now); m_NextBlink = now + Range(blinkInterval_s); }
            Emit("gaze:" + m_Gaze);
        }

        Vector3 GazePoint()
        {
            if (m_Mode != Mode.Free)
            {
                float now = Time.time, tn = NeutralTime(now), env = NeutralEnvelope(now);
                float yaw = drift_deg * Mathf.Sin(2f * Mathf.PI * tn / driftYawPeriod_s) * env;
                float pitch = 0.5f * drift_deg * Mathf.Sin(2f * Mathf.PI * tn / driftPitchPeriod_s) * env;
                return HeadPos + transform.rotation * (Quaternion.Euler(-pitch, yaw, 0f) * neutralSpot);
            }
            switch (m_Gaze)
            {
                case Gaze.Participant: { var p = Participant; return p ? p.position : HeadPos + transform.forward * 1.5f; }
                case Gaze.OwnHands: return HandsCentre;
                default: return HeadPos + transform.rotation * m_GazeOffset;
            }
        }

        void Blink(float now) { m_BlinkStart = now; Emit("blink"); }

        void StartPostureShift(float now, Vector2 target, float duration)
        {
            m_PostureFrom = m_Posture; m_PostureTarget = target; m_PostureFrom_t = now; m_PostureDur = Mathf.Max(0.2f, duration);
        }

        // ------------------------------------------------------------------ per frame
        void Update()
        {
            float now = Time.time, dt = Time.deltaTime;
            if (m_Mode == Mode.Free)
            {
                if (now >= m_GazeEnd) NextFreeGaze(now);
                if (now >= m_NextBlink) { Blink(now); m_NextBlink = now + Range(blinkInterval_s); }
                if (now >= m_PostureNext)
                {
                    StartPostureShift(now, new Vector2(Range(-postureShift_deg, postureShift_deg), Range(-postureShift_deg, postureShift_deg) * 0.6f), Range(postureShiftDuration_s) * tempo);
                    m_PostureNext = now + Range(postureInterval_s) * tempo;
                    Emit("posture");
                }
                if (now >= m_FingerNext)
                {
                    m_FingerStart = now; m_FingerIndex = m_Fingers.Count > 0 ? m_Rng.Next(m_Fingers.Count) : 0;
                    m_FingerNext = now + Range(fingerInterval_s) * tempo;
                    Emit("finger");
                }
                if (now >= m_NextMicro)
                {
                    float r = Mathf.Tan(microSaccade_deg * Mathf.Deg2Rad) * Vector3.Distance(HeadPos, GazePoint());
                    m_MicroTarget = transform.rotation * new Vector3(Range(-r, r), Range(-r, r) * 0.6f, 0f);
                    m_NextMicro = now + Range(microSaccadeInterval_s) * tempo;
                }
                m_BreathEnvelope = Mathf.MoveTowards(m_BreathEnvelope, 1f, dt * 2f);
            }
            else
            {
                // Neutral state: neutral gaze and posture, still fingers, no micro-saccades, clip held at a fixed frame;
                // breathing eases out before the cue and restarts at phase 0 at the cue (identical after every cue).
                if (m_PostureTarget != Vector2.zero) StartPostureShift(now, Vector2.zero, 0.6f * tempo);
                m_FingerStart = -10f;
                float tn = NeutralTime(now), env = NeutralEnvelope(now);
                // Small eye movements from the fixed script (eyes stay fast; only their timing is scripted).
                var off = ScriptedSaccade(tn) * env;
                float dist = Vector3.Distance(HeadPos, GazePoint());
                m_MicroTarget = transform.rotation * new Vector3(Mathf.Tan(off.x * Mathf.Deg2Rad) * dist, Mathf.Tan(off.y * Mathf.Deg2Rad) * dist, 0f);
                if (!m_ClipHeld && m_Animator && now - m_ReadyTime >= clipBlend_s * tempo + 0.02f && !m_Animator.IsInTransition(0))
                {
                    m_Animator.PlayInFixedTime(m_Animator.GetCurrentAnimatorStateInfo(0).shortNameHash, 0, windowClipTime_s + clipBlend_s * tempo);
                    m_Animator.speed = 0f;
                    m_ClipHeld = true;
                }
                if (m_Mode == Mode.Ready)
                {
                    // Between trials: breathing and blinks continue; once the hand rests, everything eases to the cue baseline.
                    m_BreathEnvelope = env;
                    if (!m_PreCue && betweenTrialBlinkInterval_s > 0.5f)
                    {
                        float prev = tn - dt, k = Mathf.Floor(tn / betweenTrialBlinkInterval_s) * betweenTrialBlinkInterval_s + 1.0f;
                        if (k > prev && k <= tn) Blink(now);
                    }
                }
                else
                {
                    float tc = now - m_CueTime;
                    m_BreathEnvelope = 1f;   // normal breathing from phase 0 at the cue
                    float prev = tc - dt;
                    foreach (float b in WindowBlinkTimes(tc))
                        if (b > prev && b <= tc) Blink(now);
                }
            }
            // Posture: eased (smoothstep) shifts.
            float pt = Mathf.Clamp01((now - m_PostureFrom_t) / m_PostureDur);
            m_Posture = Vector2.Lerp(m_PostureFrom, m_PostureTarget, pt * pt * (3f - 2f * pt));

            Vector3 g = GazePoint();
            Vector3 head = HeadPos;
            Vector3 eyeG = overrideActive ? overrideEyeTarget : g;
            if (overrideActive) g = overrideHeadTarget;
            if (!m_HasLook) { m_HeadDir = (g - head).normalized; m_EyeLook = eyeG; m_HasLook = true; m_HeadVel = 0f; }
            m_Micro = Vector3.Lerp(m_Micro, m_MicroTarget, 1f - Mathf.Exp(-40f * dt));
            m_EyeLook = Vector3.Lerp(m_EyeLook, eyeG, 1f - Mathf.Exp(-eyeFollow * dt));   // fast saccade: the eyes lead
            // Head: critically damped (eased in and out), speed-limited turn toward the gaze target, a moment after the eyes.
            if (m_Mode != Mode.Free || now - m_GazeStart > 0.12f)
            {
                Vector3 wanted = (g - head).normalized;
                float angle = Vector3.Angle(m_HeadDir, wanted);
                float smooth = overrideHeadSmooth_s > 0f ? overrideHeadSmooth_s : headTurnSmooth_s * tempo;
                float next = Mathf.SmoothDamp(angle, 0f, ref m_HeadVel, smooth, maxHeadSpeed_degps, Mathf.Max(dt, 1e-4f));
                m_HeadDir = Vector3.RotateTowards(m_HeadDir, wanted, Mathf.Max(0f, angle - next) * Mathf.Deg2Rad, 0f);
            }
            m_HandW = Mathf.MoveTowards(m_HandW, HandsIK ? handWeight : 0f, dt * 1.5f / tempo);
            m_FootW = Mathf.MoveTowards(m_FootW, plantFeet ? footWeight : 0f, dt * 1.5f / tempo);
        }

        /// <summary>Time in the neutral script: since the cue in the response window, else continuing from the last cue.</summary>
        float NeutralTime(float now) => m_Mode == Mode.Window ? now - m_CueTime : now - m_NeutralClock;

        /// <summary>1 normally; after the hand rests on the oval (before the cue) eases to 0 over baselineEase_s.</summary>
        float NeutralEnvelope(float now)
        {
            if (m_Mode != Mode.Ready || !m_PreCue) return 1f;
            float a = Mathf.Clamp01((now - m_PreCueTime) / Mathf.Max(0.05f, baselineEase_s));
            return 1f - a * a * (3f - 2f * a);
        }

        /// <summary>Eye offset (deg) of the fixed saccade script at time t after the cue (zero before the first one).</summary>
        Vector2 ScriptedSaccade(float t)
        {
            if (windowSaccadeTimes_s == null || windowSaccadeTimes_s.Length == 0 || t < windowSaccadeTimes_s[0]) return Vector2.zero;
            float rep = Mathf.Max(windowSaccadeTimes_s[windowSaccadeTimes_s.Length - 1] + 0.1f, windowSaccadeRepeat_s);
            float tt = t < rep ? t : windowSaccadeTimes_s[0] + Mathf.Repeat(t - windowSaccadeTimes_s[0], rep - windowSaccadeTimes_s[0]);
            Vector2 v = Vector2.zero;
            for (int i = 0; i < windowSaccadeTimes_s.Length && i < windowSaccadeOffsets_deg.Length; i++) if (tt >= windowSaccadeTimes_s[i]) v = windowSaccadeOffsets_deg[i];
            return v;
        }

        IEnumerable<float> WindowBlinkTimes(float upTo)
        {
            float last = 0f;
            foreach (var b in windowBlinks_s) { last = b; yield return b; }
            if (windowBlinkRepeat_s > 0.5f)
                for (float t = last + windowBlinkRepeat_s; t <= upTo + windowBlinkRepeat_s; t += windowBlinkRepeat_s) yield return t;
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (!m_HasLook) { m_Animator.SetLookAtWeight(0f); return; }
            m_Animator.SetLookAtWeight(1f, bodyWeight, headWeight, 0f, clampWeight);
            m_Animator.SetLookAtPosition(HeadPos + m_HeadDir * 1.5f);
            Vector3 fwd = m_Facing * Vector3.forward, right = m_Facing * Vector3.right;
            if (m_HandW > 0f && m_HasTable)
            {
                Vector3 c = HandsCentre + right * extraHandShift;
                SetGoal(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow, c - right * handSpread_m, m_FarEdge - fwd * 0.2f - right * 0.38f + Vector3.up * 0.02f, m_HandW);
                SetGoal(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow, c + right * handSpread_m, m_FarEdge - fwd * 0.2f + right * 0.38f + Vector3.up * 0.02f, m_HandW);
            }
            if (m_FootW > 0f && m_LKnee && m_RKnee)
            {
                // Feet flat on the floor straight under the knees (knees about 90 degrees).
                float floorY = transform.parent ? transform.parent.position.y : 0f;
                float ankle = ankleHeight_m * transform.lossyScale.y;
                PlantFoot(AvatarIKGoal.LeftFoot, AvatarIKHint.LeftKnee, m_LKnee, floorY + ankle);
                PlantFoot(AvatarIKGoal.RightFoot, AvatarIKHint.RightKnee, m_RKnee, floorY + ankle);
            }
        }

        void SetGoal(AvatarIKGoal goal, AvatarIKHint hint, Vector3 pos, Vector3 hintPos, float w)
        {
            m_Animator.SetIKPositionWeight(goal, w);
            m_Animator.SetIKPosition(goal, pos);
            m_Animator.SetIKHintPositionWeight(hint, w);
            m_Animator.SetIKHintPosition(hint, hintPos);
        }

        void PlantFoot(AvatarIKGoal goal, AvatarIKHint hint, Transform knee, float y)
        {
            Vector3 k = knee.position;
            Vector3 fwd = transform.forward;
            m_Animator.SetIKPositionWeight(goal, m_FootW);
            m_Animator.SetIKPosition(goal, new Vector3(k.x, y, k.z) + fwd * 0.03f);
            m_Animator.SetIKRotationWeight(goal, m_FootW);
            m_Animator.SetIKRotation(goal, Quaternion.LookRotation(fwd, Vector3.up));
            m_Animator.SetIKHintPositionWeight(hint, m_FootW);
            m_Animator.SetIKHintPosition(hint, k + fwd * 0.2f);
        }

        void LateUpdate()
        {
            if (!m_HasLook) return;
            float now = Time.time;
            Vector3 right = transform.right, up = transform.up;
            float phase = m_Mode == Mode.Free ? now : NeutralTime(now);
            float breath = Mathf.Sin(phase * Mathf.PI * 2f * breathingRate_hz) * breathing_deg * m_BreathEnvelope;
            if (m_Chest) m_Chest.rotation = Quaternion.AngleAxis(m_Posture.x + extraPosture.x, up) * Quaternion.AngleAxis(m_Posture.y + extraPosture.y - breath, right) * m_Chest.rotation;
            float lift = Mathf.Max(0f, breath) * 0.8f + extraShoulder;
            if (m_LShoulder) m_LShoulder.rotation = Quaternion.AngleAxis(lift, transform.forward) * m_LShoulder.rotation;
            if (m_RShoulder) m_RShoulder.rotation = Quaternion.AngleAxis(-lift, transform.forward) * m_RShoulder.rotation;
            float fd = fingerFlexDuration_s * tempo, tf = now - m_FingerStart;
            if (tf >= 0f && tf < fd && m_Fingers.Count > 0)
            {
                var f = m_Fingers[Mathf.Clamp(m_FingerIndex, 0, m_Fingers.Count - 1)];
                f.localRotation *= Quaternion.Euler(0f, 0f, Mathf.Sin(tf / fd * Mathf.PI) * fingerFlex_deg);
            }
            if (extraFinger > 0f)
                foreach (var f in m_Fingers) if (f) f.localRotation *= Quaternion.Euler(0f, 0f, extraFinger * fingerFlex_deg);
            AimEye(m_LEye, m_LEyeFwd);
            AimEye(m_REye, m_REyeFwd);
            foreach (var (smr, i, w) in m_Expr) if (smr) smr.SetBlendShapeWeight(i, w);
            foreach (var (smr, i, w, inner) in m_Brows) if (smr) smr.SetBlendShapeWeight(i, Mathf.Clamp(w + 100f * (inner ? extraBrowInner : extraBrowOuter), 0f, 100f));
            float tb = now - m_BlinkStart, close = blinkDuration_s * 0.4f, open = blinkDuration_s - close;
            BlinkWeight = tb < 0f || tb > blinkDuration_s ? 0f : tb < close ? tb / close : 1f - (tb - close) / open;
            foreach (var (smr, i) in m_Blink) if (smr) smr.SetBlendShapeWeight(i, Mathf.Clamp01(BlinkWeight) * 100f);
        }

        void AimEye(Transform eye, Vector3 localFwd)
        {
            if (!eye || localFwd == Vector3.zero) return;
            Vector3 current = eye.rotation * localFwd;
            Vector3 wanted = (m_EyeLook + m_Micro - eye.position).normalized;
            if (wanted == Vector3.zero) return;
            wanted = Vector3.RotateTowards(current, wanted, maxEyeAngle_deg * Mathf.Deg2Rad, 0f);
            eye.rotation = Quaternion.FromToRotation(current, wanted) * eye.rotation;
        }

        static Transform FindChild(Transform root, string part)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != root && t.name.EndsWith(part, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }
    }
}
