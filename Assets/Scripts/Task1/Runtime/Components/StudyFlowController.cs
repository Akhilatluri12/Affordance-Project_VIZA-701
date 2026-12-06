using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Management;
#if TASK1_META_OPENXR
using UnityEngine.XR.OpenXR.Features.Meta;
#endif

namespace XRStudy.Task1
{
    public enum StudyPhase { Setup, Calibration, Training, BlockIntro, Block, Break, End, Aborted, Faulted }

    [Serializable]
    public class SessionMetadata
    {
        public string schemaVersion, sessionId, participantId, sessionTimestamp, taskId;
        public string protocolId, protocolVersion, protocolHash;
        public long seed;
        public int counterbalanceRow;
        public string scheduleGeneratorVersion, conditionOrder, conditionOrderSource, mugOrder, mugOrderSource;
        public int trialsPerBlock, trainingTrials;
        public string agentAbsentLayout, agentPresentLayout, agentAbsentLayoutJson, agentPresentLayoutJson;
        public string responseHand, agentName, task, agentAvatar, conditionSelection, practiceObjects;
        public string appVersion, unityVersion, platform, deviceModel, operatingSystem, xrLoader;
        public float requestedRefreshRate_hz, reportedRefreshRate_hz;
        public string clock = "Time.realtimeSinceStartupAsDouble (s, monotonic); one sample per rendered frame";
        public string timingNote = "Response time = first mug contact - cue onset, both at frame resolution (~11 ms at 90 Hz). Cue onset is the application cue-request time, not photon onset.";
        public string buildInfo;
        public List<string> interruptedSessionsFoundAtStartup = new List<string>();
    }

    /// <summary>
    /// Study flow: Setup → Calibration → Training (ownership intro, recall quiz, practice) → Block → Break →
    /// Block → End. Owns the session lifecycle (protocol lock, files) and the experimenter actions.
    /// </summary>
    public class StudyFlowController : MonoBehaviour
    {
        [SerializeField] ProtocolConfig m_Protocol;
        [SerializeField] TrialManager m_Trials;
        [SerializeField] DataLogger m_Logger;
        [SerializeField] LayoutController m_Layout;
        [SerializeField] TableCalibration m_Table;
        [SerializeField] ARTableDetector m_Detector;
        [SerializeField] EffectorTracker m_Effectors;
        [SerializeField] AgentPresenceController m_Agent;
        [SerializeField] StudyPanel m_Panel;
        [SerializeField] ContactDetector m_Contacts;
        [SerializeField] FeedbackPlayer m_Feedback;
        [SerializeField] Transform m_Head;
        [SerializeField] Transform m_RightController;
        [SerializeField] Transform m_LeftController;

        [Header("Editor / desktop testing")]
        [Tooltip("Editor only: ignore Editor window focus changes. No effect in builds.")]
        [SerializeField] bool m_EditorIgnoreFocus;

        ProtocolConfig m_Cfg;
        StudySchedule m_Schedule;
        string m_SessionId = "", m_ParticipantDigits = "", m_SessionTimestamp = "", m_ParticipantId = "";
        ConditionOrderMode m_OrderMode = ConditionOrderMode.Auto;
        MugOrderMode m_MugOrderMode = MugOrderMode.Auto;
        StudyTask m_Task = StudyTask.PickPlace;             // the study task (pick & place)
        ConditionSelection m_Conditions = ConditionSelection.Both;  // session plan: with / without Alex
        int m_TrialsPerBlock;
        bool m_SessionOpen, m_Recalibrating;
        int m_CalibrationCount, m_RecallAttempts, m_BlockNumber;
        string m_LastOutcome = "";
        Coroutine m_Flow;
        InputAction m_Capture;
        bool m_CaptureWas;
        List<string> m_Interrupted = new List<string>();

        public StudyPhase Phase { get; private set; } = StudyPhase.Setup;
        public string SessionId => m_SessionId;
        public ProtocolConfig ActiveConfig => m_Cfg;
        public StudySchedule Schedule => m_Schedule;
        public bool TrialsPaused => m_Trials && m_Trials.Paused;
        /// <summary>Correct answer of the recall question on screen (debug simulator).</summary>
        public Owner? CurrentQuizAnswer { get; private set; }
        public bool AwaitingCalibrationCapture { get; private set; }

        public bool EditorIgnoreFocus
        {
            get => m_EditorIgnoreFocus;
            set { m_EditorIgnoreFocus = value; if (m_Trials) m_Trials.IgnoreFocus = Application.isEditor && value; }
        }

        public void Configure(ProtocolConfig protocol, TrialManager trials, DataLogger logger, LayoutController layout, TableCalibration table,
            ARTableDetector detector, EffectorTracker effectors, AgentPresenceController agent, StudyPanel panel, Transform head,
            Transform left, Transform right)
        {
            m_Protocol = protocol; m_Trials = trials; m_Logger = logger; m_Layout = layout; m_Table = table; m_Detector = detector;
            m_Effectors = effectors; m_Agent = agent; m_Panel = panel; m_Head = head; m_LeftController = left; m_RightController = right;
        }

        public void ConfigureFeedback(ContactDetector contacts, FeedbackPlayer feedback) { m_Contacts = contacts; m_Feedback = feedback; }

        void Awake()
        {
            m_Capture = new InputAction("CalibrationCapture", InputActionType.Button);
            m_Capture.AddBinding("<XRController>{RightHand}/primaryButton");
            m_Capture.AddBinding("<Keyboard>/c");
            m_Capture.Enable();
        }

        void OnDestroy() => m_Capture?.Dispose();

        void Start()
        {
            m_Trials.IgnoreFocus = Application.isEditor && m_EditorIgnoreFocus;
            m_Logger.LoggingFailed += OnLoggingFailed;
            // The agent's response-window segment (hand rested -> cue -> trial end) is identical in every trial.
            m_Trials.TrialReady += () =>
            {
                m_Agent.RestartIdle();
                // The participant's seated eye position (hand resting, looking at the table) during practice, for the cards.
                if (Phase == StudyPhase.Training && m_Head) m_EyeSamples.Add(m_Head.position);
            };
            m_Trials.CueOnset += () => m_Agent.CueOnset();
            m_Trials.TrialEnded += () => m_Agent.TrialEnded();
            // Deliberate manipulation: the agent reacts when the participant picks up the AGENT'S mug (experimental trials
            // with the agent present only). It only listens to the trial's pick; nothing measured changes.
            m_Trials.MugPicked += (mug, rec, t) =>
            {
                var p = rec.planned;
                if (p == null || p.training || p.presence != PresenceCondition.AgentPresent || !m_Agent.Present) return;
                if (mug.Owner == Owner.AgentOwned) m_Agent.ReactToPick(mug.transform, p.plannedTrialId, p.targetOwner.ToString(), mug.DisplayName, t);
                // Own or neutral mug (wrong picks included): mild ambient movement, never toward any mug.
                else m_Agent.AmbientOnPick(p.plannedTrialId, p.targetOwner.ToString(), mug.Owner.ToString(), mug.DisplayName, t);
            };
            m_Agent.BehaviourFinished += (plannedId, target, role, mugName, type, grab, start, lookUp, ret, end, endedBy) =>
                m_Logger.LogAgentReaction(plannedId, target, mugName, grab, start, lookUp, ret, end, endedBy, role, type);
            m_Trials.TrialCommitted += r => m_LastOutcome = $"{r.planned.plannedTrialId} {r.outcome}" +
                (r.ResponseTime.HasValue ? $" RT {r.ResponseTime.Value * 1000:0} ms" : "");
            m_TrialsPerBlock = m_Protocol ? m_Protocol.trialsPerBlock : 12;
            m_OrderMode = m_Protocol ? m_Protocol.conditionOrder : ConditionOrderMode.Auto;
            m_MugOrderMode = m_Protocol ? m_Protocol.mugOrder : MugOrderMode.Auto;
            m_Conditions = m_Protocol ? m_Protocol.defaultConditions : ConditionSelection.Both;
            m_Flow = StartCoroutine(Flow());
        }

        // =================================================================== Flow

        IEnumerator Flow()
        {
            yield return null; // let tracking start
            InitialPlacement();
            yield return Setup();
            if (!m_SessionOpen) yield break;
            yield return Calibration(false);
            // Run the session plan: each task's practice, then its blocks (with / without Alex as selected).
            bool firstTraining = true;
            m_BlockNumber = 0;
            foreach (var block in m_Schedule.sequence)
            {
                if (block.training)
                {
                    yield return Training(block, firstTraining);
                    firstTraining = false;
                }
                else
                {
                    m_BlockNumber++;
                    yield return BlockIntro(block);
                    if (Phase == StudyPhase.Faulted || !RequireAssignment("the experimental trials")) yield break;
                    yield return RunBlock(block, (k, n) => $"Block {m_BlockNumber} of {m_Schedule.blocks.Count}  ·  Trial {k} of {n}");
                    if (m_BlockNumber < m_Schedule.blocks.Count && !NextIsTraining(block)) yield return Break();
                }
                if (Phase == StudyPhase.Faulted || Phase == StudyPhase.Aborted) yield break;
            }
            End("Completed");
        }

        bool NextIsTraining(ScheduledBlock block)
        {
            int i = m_Schedule.sequence.IndexOf(block);
            return i >= 0 && i + 1 < m_Schedule.sequence.Count && m_Schedule.sequence[i + 1].training;
        }

        void InitialPlacement()
        {
            var saved = TableCalibration.Load();
            if (saved != null) m_Table.Apply(saved, false);
            else PlaceTableInFrontOfHead();
            var layout = m_Protocol ? m_Protocol.agentAbsentLayout : null;
            m_Layout.Apply(layout, 0);
            SetMugsVisible(false);
            m_Layout.HandRest.Show(HandRestMarker.Visual.Hidden);
        }

        void PlaceTableInFrontOfHead()
        {
            Vector3 fwd = m_Head ? m_Head.forward : Vector3.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Vector3 head = m_Head ? m_Head.position : new Vector3(0f, 1.2f, 0f);
            m_Table.Preview(new TableCalibrationData { position = head + fwd.normalized * 0.3f - Vector3.up * 0.45f, yaw_deg = Quaternion.LookRotation(fwd).eulerAngles.y });
        }

        void SetMugsVisible(bool v)
        {
            foreach (var m in m_Layout.Mugs) if (m) m.gameObject.SetActive(v);
        }

        // ------------------------------------------------------------------- Setup (experimenter)

        IEnumerator Setup()
        {
            Phase = StudyPhase.Setup;
            string root = SessionWriter.SessionsRoot(Application.persistentDataPath);
            try { m_Interrupted = SessionWriter.MarkInterruptedSessions(root); } catch (Exception e) { Debug.LogWarning(e.Message); }
            var problems = m_Protocol ? m_Protocol.Validate() : new List<string> { "No protocol assigned." };
            if (problems.Count > 0)
            {
                m_Panel.Show("Setup problem", string.Join("\n", problems), "Fix the protocol asset and restart.");
                yield break;
            }

            int step = 0;
            bool start = false;
            while (!start)
            {
                string pid = "P" + m_ParticipantDigits;
                switch (step)
                {
                    case 0:
                        var keys = new List<PanelButton>();
                        foreach (var d in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" })
                            keys.Add(new PanelButton(d, () => { if (m_ParticipantDigits.Length < 6) m_ParticipantDigits += d; }, ButtonStyle.Normal, "digit" + d));
                        keys.Add(new PanelButton("Delete", () => { if (m_ParticipantDigits.Length > 0) m_ParticipantDigits = m_ParticipantDigits.Substring(0, m_ParticipantDigits.Length - 1); }, ButtonStyle.Normal, "delete"));
                        keys.Add(new PanelButton("Next", () => { if (m_ParticipantDigits.Length > 0) step = 1; }, m_ParticipantDigits.Length > 0 ? ButtonStyle.Primary : ButtonStyle.Normal, "next"));
                        m_Panel.Show("Setup (experimenter)", $"Participant ID:  <b>{(m_ParticipantDigits.Length > 0 ? pid : "P_")}</b>\nType the participant number.",
                            "Step 1 of 4", keys.ToArray());
                        break;
                    case 1:
                        var auto = ScheduleGenerator.AutoFirstCondition(pid);
                        var b1 = new List<PanelButton>
                        {
                            new PanelButton("With & without Alex", () => m_Conditions = ConditionSelection.Both, Sel(m_Conditions == ConditionSelection.Both), "cond-both"),
                            new PanelButton("Without Alex only", () => m_Conditions = ConditionSelection.AgentAbsentOnly, Sel(m_Conditions == ConditionSelection.AgentAbsentOnly), "cond-absent"),
                            new PanelButton("With Alex only", () => m_Conditions = ConditionSelection.AgentPresentOnly, Sel(m_Conditions == ConditionSelection.AgentPresentOnly), "cond-present"),
                        };
                        if (m_Conditions == ConditionSelection.Both)
                        {
                            b1.Add(new PanelButton("Order: Auto", () => m_OrderMode = ConditionOrderMode.Auto, Sel(m_OrderMode == ConditionOrderMode.Auto), "order-auto"));
                            b1.Add(new PanelButton("Without Alex first", () => m_OrderMode = ConditionOrderMode.AbsentFirst, Sel(m_OrderMode == ConditionOrderMode.AbsentFirst), "order-absent"));
                            b1.Add(new PanelButton("With Alex first", () => m_OrderMode = ConditionOrderMode.PresentFirst, Sel(m_OrderMode == ConditionOrderMode.PresentFirst), "order-present"));
                        }
                        b1.Add(new PanelButton("Back", () => step = 0, ButtonStyle.Normal, "back"));
                        b1.Add(new PanelButton("Next", () => step = 2, ButtonStyle.Primary, "next"));
                        m_Panel.Show("Session plan (experimenter)",
                            $"Task: <b>Pick & place</b>   ·   Alex: <b>{ConditionsName(m_Conditions)}</b>" +
                            (m_Conditions == ConditionSelection.Both ? $"\nOrder Auto for {pid} = {(auto == PresenceCondition.AgentAbsent ? "without Alex first" : "with Alex first")}" : ""),
                            "Step 2 of 4", b1.ToArray());
                        break;
                    case 2:
                        var layout = m_Protocol.agentAbsentLayout;
                        string autoOrder = layout.OrderLabel(ScheduleGenerator.AutoMugOrder(pid), o => m_Protocol.Visual(o).label);
                        string fixedOrder = layout.OrderLabel(0, o => m_Protocol.Visual(o).label);
                        int balanced = m_Protocol.BalancedTrialsPerBlock(m_TrialsPerBlock);
                        m_Panel.Show("Setup (experimenter)",
                            $"Trials per block: <b>{balanced}</b> (multiple of 3)\nMug order (left to right): Auto = {autoOrder}, Fixed = {fixedOrder}",
                            "Step 3 of 4",
                            new PanelButton("- 3", () => m_TrialsPerBlock = Math.Max(3, balanced - 3), ButtonStyle.Normal, "trials-minus"),
                            new PanelButton("+ 3", () => m_TrialsPerBlock = Math.Min(60, balanced + 3), ButtonStyle.Normal, "trials-plus"),
                            new PanelButton("Order: Auto", () => m_MugOrderMode = MugOrderMode.Auto, Sel(m_MugOrderMode == MugOrderMode.Auto), "mug-auto"),
                            new PanelButton("Order: Fixed", () => m_MugOrderMode = MugOrderMode.Fixed, Sel(m_MugOrderMode == MugOrderMode.Fixed), "mug-fixed"),
                            new PanelButton("Back", () => step = 1, ButtonStyle.Normal, "back"),
                            new PanelButton("Next", () => step = 3, ButtonStyle.Primary, "next"));
                        break;
                    default:
                        bool storage = StorageWritable(root);
                        var sb = new StringBuilder();
                        sb.AppendLine($"Participant <b>{pid}</b>  ·  Mugs: {m_MugOrderMode}  ·  {m_Protocol.BalancedTrialsPerBlock(m_TrialsPerBlock)} trials/block");
                        sb.AppendLine($"<b>Counterbalancing row:</b> {ScheduleGenerator.CounterbalanceRow(pid) + 1} of {ScheduleGenerator.CounterbalanceRows}");
                        sb.AppendLine("<b>Run order:</b> " + PlanSummary(pid));
                        sb.AppendLine((storage ? "OK" : "<color=#ff7070>FAIL</color>") + "  storage   " +
                                      (m_Effectors.HeadTracked ? "OK" : "<color=#ffb040>check</color>") + "  head tracking");
                        if (m_Interrupted.Count > 0) sb.AppendLine($"{m_Interrupted.Count} earlier session(s) marked Interrupted.");
                        m_Panel.Show("Setup (experimenter)", sb.ToString(), "Step 4 of 4",
                            new PanelButton("Back", () => step = 2, ButtonStyle.Normal, "back"),
                            new PanelButton("Start session", () => { if (storage) start = true; }, storage ? ButtonStyle.Primary : ButtonStyle.Normal, "start"));
                        break;
                }
                yield return null;
            }
            if (!OpenSession("P" + m_ParticipantDigits)) { Phase = StudyPhase.Faulted; yield break; }
            if (m_RestoreAssignment != null) yield return ResumePrompt();
        }

        /// <summary>
        /// The participant has an unfinished (interrupted) session: the experimenter decides whether to keep its mug choice
        /// (Resume) or let the participant choose again (Start new, which deletes the saved choice). Nothing is restored
        /// without this confirmation.
        /// </summary>
        IEnumerator ResumePrompt()
        {
            var rec = m_RestoreAssignment;
            int answer = 0;
            while (answer == 0)
            {
                m_Panel.Show($"Resume session for {m_ParticipantId}?",
                    $"{m_ParticipantId} has an unfinished session ({rec.sessionId}, mug chosen {rec.selectionTimestampUtc}, {rec.trials.Count} trial(s) recorded). " +
                    $"The participant chose the <b>{rec.chosenMugName}</b>.\n<b>Resume</b> keeps that choice (the mug choice step is skipped). <b>Start new</b> lets the participant choose again.",
                    "Experimenter",
                    new PanelButton("Resume", () => answer = 1, ButtonStyle.Normal, "resume"),
                    new PanelButton("Start new", () => answer = 2, ButtonStyle.Primary, "start-new"));
                yield return null;
            }
            if (answer == 2)
            {
                MugAssigner.ClearRecovery(SessionWriter.SessionsRoot(Application.persistentDataPath), m_ParticipantId);
                m_RestoreAssignment = null;
            }
            m_Logger.LogSessionEvent(answer == 1 ? "ResumeConfirmed" : "ResumeDeclined", rec.sessionId);
            m_Logger.Flush(true);
        }

        /// <summary>
        /// Guard: the ownership briefing, the Quick check and the experimental trials need the participant's mug choice.
        /// Without it the session stops with a clear error - there is never a default mug.
        /// </summary>
        bool RequireAssignment(string where)
        {
            bool ok = m_MugAssigned;
            foreach (var m in m_Layout.Mugs) ok &= m && m.RoleAssigned;
            if (ok) return true;
            string msg = $"No mug assignment before {where}: the participant has not chosen their mug. The session was stopped (no default mug is ever used).";
            Debug.LogError("[Task1] " + msg);
            m_Logger?.LogSessionEvent("OwnershipGuard", msg);
            m_Logger?.Flush(true);
            EnterFault(msg);
            return false;
        }

        static string ConditionsName(ConditionSelection c) => c == ConditionSelection.AgentAbsentOnly ? "without Alex only" : c == ConditionSelection.AgentPresentOnly ? "with Alex only" : "with & without";

        /// <summary>Readable run order for the setup summary, e.g. "Practice (shapes) → without Alex (12) → with Alex (12)".</summary>
        string PlanSummary(string pid)
        {
            var preview = ScheduleGenerator.Generate(m_Protocol, 1, "preview", pid, m_OrderMode, m_MugOrderMode, m_TrialsPerBlock, m_Conditions);
            var parts = new List<string>();
            foreach (var b in preview.sequence)
            {
                parts.Add(b.training ? (m_Protocol.practiceWithShapes ? "Practice (shapes)" : "Practice")
                    : $"{(b.presence == PresenceCondition.AgentPresent ? "with" : "without")} Alex ({b.trials.Count})");
            }
            return string.Join("  →  ", parts);
        }

        /// <summary>Debug / test hook: choose the session plan on the setup screen.</summary>
        public void DebugSetPlan(ConditionSelection conditions) => m_Conditions = conditions;
        public StudyTask Task => m_Task;
        public ConditionSelection Conditions => m_Conditions;

        static ButtonStyle Sel(bool selected) => selected ? ButtonStyle.Selected : ButtonStyle.Normal;

        /// <summary>Debug / test hook: fills the setup screen.</summary>
        public void DebugSetParticipant(string digits) { m_ParticipantDigits = digits; }

        float m_LastStorageCheck = -10f;
        bool m_StorageOk;
        bool StorageWritable(string root)
        {
            if (Time.unscaledTime - m_LastStorageCheck < 2f) return m_StorageOk;
            m_LastStorageCheck = Time.unscaledTime;
            try
            {
                Directory.CreateDirectory(root);
                string probe = Path.Combine(root, ".write_probe");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                m_StorageOk = true;
            }
            catch { m_StorageOk = false; }
            return m_StorageOk;
        }

        bool OpenSession(string participantId)
        {
            m_Cfg = m_Protocol.CreateFrozenCopy();
            m_ParticipantId = participantId;
            long seed = m_Cfg.seed != 0 ? m_Cfg.seed : StudyRng.NewSeed();
            var now = DateTime.UtcNow;
            m_SessionTimestamp = now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            m_SessionId = $"{m_Cfg.taskId}_{participantId}_{now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}";
            string responsesName = $"{participantId}_{now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.csv";
            SessionWriter writer;
            try { writer = SessionWriter.Create(SessionWriter.SessionsRoot(Application.persistentDataPath), m_SessionId, participantId, m_Cfg.schemaVersion, responsesName); }
            catch (Exception e) { m_Panel.Show("Setup problem", "Could not create the session folder:\n" + e.Message, ""); return false; }

            m_Schedule = ScheduleGenerator.Generate(m_Cfg, seed, m_SessionId, participantId, m_OrderMode, m_MugOrderMode, m_TrialsPerBlock, m_Conditions);
            m_Logger.Begin(writer, m_SessionId, participantId, m_SessionTimestamp, m_Cfg, seed, m_Schedule.conditionOrder, m_Schedule.mugOrderLabel);
            var man = writer.Manifest;
            man.protocolId = m_Cfg.protocolId; man.protocolVersion = m_Cfg.protocolVersion; man.protocolHash = m_Cfg.ComputeHash(); man.seed = seed;
            man.plannedTrials = 0;
            foreach (var b in m_Schedule.blocks) man.plannedTrials += b.trials.Count;
            man.exportRoute = $"adb pull /sdcard/Android/data/{Application.identifier}/files/{SessionWriter.RootFolderName}/{m_SessionId}";

            // Each mug keeps its own identity (look, name) and slot; roles are provisional until the participant chooses.
            foreach (var mug in m_Layout.Mugs)
            {
                var id = m_Cfg.Visual(mug.IdentityKey);
                mug.ClearRole(id.label);
                mug.ApplyIdentity(id);
            }
            m_SessionSeed = seed;
            m_MugAssigned = false;
            m_RestoreAssignment = MugAssigner.LoadRestorable(SessionWriter.SessionsRoot(Application.persistentDataPath), participantId);
            m_Task = m_Schedule.sequence[0].trials[0].task;
            m_Layout.SetTask(m_Task);
            if (m_Layout.Pad) m_Layout.Pad.SetLabel(m_Cfg.padLabel);
            m_Agent.SetAvatar(m_Cfg.agentAvatar);
            m_Agent.SetParticipant(ScheduleGenerator.ParticipantNumber(participantId));
            m_Layout.tableWidth_m = m_Cfg.realTableWidth_m;
            m_Layout.tableDepth_m = m_Cfg.realTableDepth_m;

            var meta = new SessionMetadata
            {
                schemaVersion = m_Cfg.schemaVersion, sessionId = m_SessionId, participantId = participantId, sessionTimestamp = m_SessionTimestamp,
                taskId = m_Cfg.taskId, protocolId = m_Cfg.protocolId, protocolVersion = m_Cfg.protocolVersion, protocolHash = man.protocolHash,
                seed = seed, counterbalanceRow = m_Schedule.counterbalanceRow, scheduleGeneratorVersion = ScheduleGenerator.Version, conditionOrder = m_Schedule.conditionOrder,
                conditionOrderSource = m_Schedule.conditionOrderSource, mugOrder = m_Schedule.mugOrderLabel, mugOrderSource = m_Schedule.mugOrderSource,
                trialsPerBlock = m_Schedule.trialsPerBlock, trainingTrials = m_Schedule.training.trials.Count,
                agentAbsentLayout = m_Cfg.agentAbsentLayout.layoutName, agentPresentLayout = m_Cfg.agentPresentLayout.layoutName,
                agentAbsentLayoutJson = JsonUtility.ToJson(m_Cfg.agentAbsentLayout), agentPresentLayoutJson = JsonUtility.ToJson(m_Cfg.agentPresentLayout),
                responseHand = m_Cfg.responseHand.ToString(), agentName = m_Cfg.agentName, task = "PickPlace", conditionSelection = m_Schedule.conditionSelection, practiceObjects = PracticeObjectsDescription(),
                agentAvatar = m_Agent.Avatar.ToString(), appVersion = Application.version,
                unityVersion = Application.unityVersion, platform = Application.platform.ToString(), deviceModel = SystemInfo.deviceModel,
                operatingSystem = SystemInfo.operatingSystem, xrLoader = XRGeneralSettings.Instance?.Manager?.activeLoader?.name ?? "none",
                requestedRefreshRate_hz = RequestRefreshRate(m_Cfg.targetRefreshRate_hz), reportedRefreshRate_hz = ReadRefreshRate(),
                buildInfo = LoadBuildInfo(), interruptedSessionsFoundAtStartup = m_Interrupted
            };
            bool ok = m_Logger.WriteJsonOnce("protocol_config.json", m_Cfg.ToJson(), "Frozen protocol parameters used for this session.")
                      && m_Logger.WriteJsonOnce("session_metadata.json", JsonUtility.ToJson(meta, true), "Session, layouts, device and version metadata.")
                      && m_Logger.WriteJsonOnce("schedule.json", JsonUtility.ToJson(m_Schedule, true), "Generated schedule (reproducible from the seed).")
                      && m_Logger.WriteJsonOnce("schedule.csv", m_Schedule.ToCsv(), "Generated schedule, one row per planned trial.");
            if (!ok) { m_Panel.Show("Logging problem", "Could not save the session files.", ""); return false; }

            m_Trials.Initialize(m_Cfg, seed);
            RegisterPoseSources();
            m_SessionOpen = true;
            m_Logger.LogSessionEvent("SessionStarted", $"seed={seed} order={m_Schedule.conditionOrder} mugs={m_Schedule.mugOrderLabel}");
            m_Logger.Flush(true);
            return true;
        }

        void RegisterPoseSources()
        {
            m_Logger.ClearPoseSources();
            m_Logger.AddPoseSource("head", m_Head, () => m_Effectors.HeadTracked);
            m_Logger.AddPoseSource("controller_left", m_LeftController, () => true);
            m_Logger.AddPoseSource("controller_right", m_RightController, () => true);
            foreach (var hand in new[] { StudyHand.Left, StudyHand.Right })
            {
                var h = hand;
                m_Logger.AddPointSource(h == StudyHand.Left ? "effector_left_rest" : "effector_right_rest", () =>
                {
                    foreach (var e in m_Effectors.Active) if (e.hand == h) return (true, e.restPoint);
                    return (false, Vector3.zero);
                });
            }
            foreach (var mug in m_Layout.Mugs) m_Logger.AddPoseSource("mug_" + mug.Label, mug.transform, () => true);
        }

        static string LoadBuildInfo()
        {
            var ta = Resources.Load<TextAsset>("Task1BuildInfo");
            return ta ? ta.text : "unavailable (Editor)";
        }

        static XRDisplaySubsystem Display() => XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRDisplaySubsystem>();

        static float RequestRefreshRate(float hz)
        {
#if TASK1_META_OPENXR && !UNITY_EDITOR
            var d = Display();
            if (d != null && hz > 0f) { try { d.TryRequestDisplayRefreshRate(hz); } catch (Exception e) { Debug.LogWarning(e.Message); } }
#endif
            return hz;
        }

        static float ReadRefreshRate()
        {
            var d = Display();
            return d != null && d.TryGetDisplayRefreshRate(out float hz) ? hz : 0f;
        }

        // ------------------------------------------------------------------- Calibration (experimenter)

        IEnumerator Calibration(bool midSession)
        {
            var previousPhase = Phase;
            Phase = StudyPhase.Calibration;
            m_Recalibrating = true;
            // Mugs are fixed (kinematic) while the table preview moves; physics returns afterwards.
            m_Layout.SetTask(StudyTask.Touch);
            SetMugsVisible(true);
            m_Layout.HandRest.Show(HandRestMarker.Visual.Idle);
            var saved = m_Table.HasCalibration ? m_Table.Data : null;
            bool done = false;
            TableCalibrationData preset = null;

            if (saved != null && !midSession)
            {
                int choice = 0;
                while (choice == 0)
                {
                    m_Panel.Show("Table calibration (experimenter)",
                        $"A saved calibration was found ({saved.method}).\nCheck that the blue oval sits on the near edge of the real table and the mugs sit on its surface.",
                        "", new PanelButton("Use saved", () => choice = 1, ButtonStyle.Primary, "use-saved"),
                        new PanelButton("Recalibrate", () => choice = 2, ButtonStyle.Normal, "recalibrate"));
                    yield return null;
                }
                // A saved calibration can be stale (headset recentred, boundary redrawn, or a bad earlier capture), so it is
                // re-checked against the real table with a fingertip touch like a new one.
                if (choice == 1) preset = saved;
            }

            while (!done)
            {
                // 0 = fingertip (default), 1 = room-setup table, 2 = controller laid flat (fallback).
                int mode = 0;
                bool cancel = false;
                AwaitingCalibrationCapture = true;
                TableCalibrationData captured = null;
                if (preset != null) { captured = preset; preset = null; captured.method = "UsedSaved"; }
                m_CaptureWas = m_Capture.IsPressed();
                var gripStill = new List<(float t, Vector3 p)>();
                var touches = new List<Vector3>();
                var still = new List<(float t, Vector3 p)>();
                bool needLift = false;
                Vector3 lastCapture = Vector3.zero;
                string problem = "";
                var markers = new List<GameObject>();
                void ClearMarkers() { foreach (var g in markers) if (g) Destroy(g); markers.Clear(); }
                void Restart() { touches.Clear(); still.Clear(); needLift = false; ClearMarkers(); }
                var otherButtons = new List<PanelButton>();
                while (captured == null && !cancel)
                {
                    if (mode == 0)
                    {
                        // Hand tracking only: a fingertip pad touching the table is a well-defined point (a controller is not).
                        bool have = m_Effectors.TryGetPointer(StudyHand.Right, out var tip, out bool isHand) && isHand;
                        float now = Time.unscaledTime;
                        if (have)
                        {
                            if (needLift) { if (Vector3.Distance(tip, lastCapture) > 0.05f) needLift = false; still.Clear(); }
                            else
                            {
                                still.Add((now, tip));
                                while (still.Count > 0 && now - still[0].t > m_Cfg.calibrationCaptureHold_s + 0.05f) still.RemoveAt(0);
                                Vector3 mean = Vector3.zero; foreach (var x in still) mean += x.p; mean /= Mathf.Max(1, still.Count);
                                bool steady = true; foreach (var x in still) if (Vector3.Distance(x.p, mean) > m_Cfg.calibrationStillRadius_m) { steady = false; break; }
                                if (!steady) { still.RemoveRange(0, Mathf.Max(0, still.Count - 1)); }
                                else if (still.Count > 5 && now - still[0].t >= m_Cfg.calibrationCaptureHold_s)
                                {
                                    still.Clear();
                                    float belowEyes = (m_Head ? m_Head.position.y : mean.y + 0.5f) - (mean.y - m_Cfg.fingertipOnTableHeight_m);
                                    if (belowEyes < m_Cfg.tableMinBelowEyes_m || belowEyes > m_Cfg.tableMaxBelowEyes_m)
                                    { problem = $"That point is {belowEyes * 100f:0} cm below your eyes - not the table top. Put your fingertip ON the table at its front edge."; m_Feedback?.Incorrect(); needLift = true; lastCapture = mean; }
                                    else if (touches.Count == 1 && Mathf.Abs(mean.y - touches[0].y) > m_Cfg.calibrationMaxHeightDiff_m)
                                    { problem = $"That touch was {Mathf.Abs(mean.y - touches[0].y) * 100f:0.0} cm higher/lower than the first one. Touch the table top itself, right at its front edge."; m_Feedback?.Incorrect(); needLift = true; lastCapture = mean; }
                                    else if (touches.Count == 1 && Vector3.Distance(new Vector3(mean.x, 0, mean.z), new Vector3(touches[0].x, 0, touches[0].z)) < m_Cfg.calibrationMinSpan_m)
                                    { problem = $"The two touches must be at least {m_Cfg.calibrationMinSpan_m * 100f:0} cm apart along the edge."; m_Feedback?.Incorrect(); needLift = true; lastCapture = mean; }
                                    else
                                    {
                                        problem = "";
                                        touches.Add(mean);
                                        needLift = true; lastCapture = mean;
                                        m_Feedback?.Correct();
                                        var mk = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                                        Destroy(mk.GetComponent<Collider>());
                                        mk.transform.position = mean; mk.transform.localScale = Vector3.one * 0.012f;
                                        markers.Add(mk);
                                        if (touches.Count == 2)
                                            captured = TableCalibration.FromEdgeTouches(touches[0], touches[1], m_Cfg.fingertipOnTableHeight_m);
                                    }
                                }
                            }
                        }
                        string step = touches.Count == 0
                            ? "<b>Touch 1 of 2:</b> with your RIGHT index fingertip, touch the table top right at its FRONT EDGE, about 25 cm to the LEFT of the participant's seat centre. Hold still for a second."
                            : needLift ? "Got it. Lift your finger." 
                            : "<b>Touch 2 of 2:</b> now touch the front edge about 25 cm to the RIGHT of the seat centre. Hold still for a second.";
                        m_Panel.Show("Table calibration (experimenter)",
                            "Put the controllers down. " + step + (problem.Length > 0 ? $"\n<color=#ffb040>{problem}</color>" : ""),
                            !have ? "Put the controllers down and show your right hand to the headset..." : still.Count > 5 ? "Hold still..." : "Right hand tracked",
                            new PanelButton("Start over", Restart, ButtonStyle.Normal, "restart"),
                            new PanelButton("Use room-setup table", () => { Restart(); mode = 1; m_Detector.Begin(); }, ButtonStyle.Normal, "auto-detect"),
                            new PanelButton("Controller on table", () => { Restart(); mode = 2; }, ButtonStyle.Normal, "use-controller"),
                            new PanelButton(midSession ? "Cancel" : "Use saved", () => cancel = true, ButtonStyle.Normal, "cancel"));
                    }
                    else if (mode == 1)
                    {
                        var found = m_Detector.TryGetTable();
                        if (found != null) m_Table.Preview(found);
                        m_Panel.Show("Table calibration (experimenter)", "Automatic table detection uses the table from the headset's room setup (Space Setup). Its edge can be a few centimetres off - the fingertip method is more accurate.\n" + m_Detector.Status, "",
                            new PanelButton("Use detected table", () => { if (found != null) captured = found; }, found != null ? ButtonStyle.Primary : ButtonStyle.Normal, "use-detected"),
                            new PanelButton("Use fingertip instead", () => { mode = 0; m_Detector.Stop(); }, ButtonStyle.Normal, "use-fingertip"));
                    }
                    else
                    {
                        // Controller lying flat on the table, pointing across it; its own A button captures. Only a real,
                        // still controller counts: once a controller is put down Quest switches to hand tracking, and the
                        // "right controller" pose and trigger then come from the HAND (a pinch is a trigger press), which is
                        // what put the table in mid-air before.
                        bool tracked = TryGetRightGrip(out var grip, out bool aPressed);
                        bool gripResting = false;
                        if (tracked)
                        {
                            m_Table.Preview(TableCalibration.FromController(grip, m_Cfg.controllerOnTableHeight_m));
                            gripResting = TableCalibration.IsStill(gripStill, Time.unscaledTime, grip.position, 0.004f, 0.5f, out _);
                        }
                        else gripStill.Clear();
                        m_Panel.Show("Table calibration (experimenter)",
                            "Lay the RIGHT controller flat on the table (buttons up), centred on the near edge, pointing across the table. Keep your hand off it except one finger, and press its A button. Then you will touch the table once with your fingertip to set the exact height.",
                            !tracked ? "Right controller not tracked - wake it up (press a button) and lay it on the table." : gripResting ? "Controller lying still - press A." : "Wait until the controller lies still...",
                            new PanelButton("Use fingertip instead", () => mode = 0, ButtonStyle.Normal, "use-fingertip"));
                        if (tracked && gripResting && aPressed && !m_CaptureWas)
                            captured = TableCalibration.FromController(grip, m_Cfg.controllerOnTableHeight_m);
                        m_CaptureWas = aPressed;
                    }
                    if (m_DebugCalibration != null) { captured = m_DebugCalibration; m_DebugCalibration = null; }
                    yield return null;
                }
                ClearMarkers();
                AwaitingCalibrationCapture = false;
                m_Detector.Stop();
                if (cancel)
                {
                    if (m_Table.HasCalibration) m_Table.Apply(m_Table.Data, false);
                    else PlaceTableInFrontOfHead();
                    if (m_Table.HasCalibration || midSession) break;
                    continue;
                }

                captured.heightNudge_m = 0f;
                // The table itself rarely changes: keep the last measured depth (far edge) unless this one has its own.
                if (captured.depth_m <= 0f) captured.depth_m = m_Table.Data != null && m_Table.Data.depth_m > 0f ? m_Table.Data.depth_m : (TableCalibration.Load()?.depth_m ?? 0f);
                if (captured.spaceBehind_m <= 0f) captured.spaceBehind_m = m_Table.Data != null && m_Table.Data.spaceBehind_m > 0f ? m_Table.Data.spaceBehind_m : (TableCalibration.Load()?.spaceBehind_m ?? 0f);
                bool roomOverride = false;
                m_Table.Apply(captured, true);
                ApplyCurrentLayout();
                m_Layout.ShowFarEdgeMarker(true);
                int verdict = 0;
                var hStill = new List<(float t, Vector3 p)>();
                bool hLift = false; Vector3 hLast = Vector3.zero;
                // The table height must be confirmed by a fingertip on the real table (any method, including a saved
                // calibration). The fingertip calibration already measured it with two touches.
                bool heightVerified = captured.method == "Fingertip";
                string heightNote = heightVerified ? "" : "Touch the table top beside a mug with your RIGHT index fingertip and hold still for a second - the height snaps to the real surface.";
                while (verdict == 0)
                {
                    if (m_Effectors.TryGetPointer(StudyHand.Right, out var tip, out bool isHand) && isHand)
                    {
                        float now = Time.unscaledTime;
                        if (hLift) { if (Vector3.Distance(tip, hLast) > 0.05f) hLift = false; hStill.Clear(); }
                        else if (TableCalibration.IsStill(hStill, now, tip, m_Cfg.calibrationStillRadius_m, m_Cfg.calibrationCaptureHold_s, out var mean))
                        {
                            hLift = true; hLast = mean; hStill.Clear();
                            float surface = mean.y - m_Cfg.fingertipOnTableHeight_m;
                            float before = m_Table.TablePose.position.y;
                            float belowEyes = (m_Head ? m_Head.position.y : surface + 0.5f) - surface;
                            // A seated person's table top is well below the eyes (a finger held still in the air is not), and the
                            // touch must be beside the mugs (a hand resting on the lap or the chair is not).
                            float nearMugs = HorizontalDistanceToStudyObjects(mean);
                            if (nearMugs > m_Cfg.heightTouchMaxDistanceFromMugs_m)
                            {
                                m_Feedback?.Incorrect();
                                heightNote = $"That touch was {nearMugs * 100f:0} cm away from the mugs. Touch the table right beside a mug.";
                            }
                            else if (belowEyes >= m_Cfg.tableMinBelowEyes_m && belowEyes <= m_Cfg.tableMaxBelowEyes_m)
                            {
                                m_Table.SetSurfaceHeight(surface);
                                ApplyCurrentLayout();
                                m_Feedback?.Correct();
                                heightVerified = true;
                                heightNote = $"Height set from your fingertip (moved {(surface - before) * 1000f:+0;-0;0} mm). Touch again to re-check, or press Looks right.";
                                m_Logger.LogSessionEvent("CalibrationHeightTouch", $"delta_mm={(surface - before) * 1000f:0.0} belowEyes_m={belowEyes:0.000}");
                            }
                            else
                            {
                                m_Feedback?.Incorrect();
                                heightNote = $"That touch was {belowEyes * 100f:0} cm below your eyes - not the table top. Put your fingertip ON the table and hold still.";
                            }
                        }
                    }
                    float surfaceY = m_Table.TablePose.position.y;
                    float eyes = m_Head ? m_Head.position.y - surfaceY : float.NaN;
                    var roomLayout = ScheduleGenerator.LayoutFor(m_Cfg ? m_Cfg : m_Protocol, PresenceCondition.AgentPresent);
                    bool roomOk = m_Layout.RoomFit(roomLayout, m_Table.Data.spaceBehind_m, out string roomMsg);
                    bool canAccept = roomOk || roomOverride;
                    var buttons = new List<PanelButton>
                    {
                        new PanelButton("Space behind +5 cm", () => { m_Table.SetSpaceBehind(m_Table.Data.spaceBehind_m + 0.05f); }, ButtonStyle.Normal, "space-plus"),
                        new PanelButton("Space behind -5 cm", () => { m_Table.SetSpaceBehind(m_Table.Data.spaceBehind_m - 0.05f); }, ButtonStyle.Normal, "space-minus"),
                        new PanelButton("Raise 2 mm", () => { m_Table.NudgeHeight(0.002f); }, ButtonStyle.Normal, "raise"),
                        new PanelButton("Lower 2 mm", () => { m_Table.NudgeHeight(-0.002f); }, ButtonStyle.Normal, "lower"),
                        new PanelButton("Far edge +2 cm", () => { m_Table.SetDepth(m_Layout.TableDepth + 0.02f); ApplyCurrentLayout(); }, ButtonStyle.Normal, "depth-plus"),
                        new PanelButton("Far edge -2 cm", () => { m_Table.SetDepth(m_Layout.TableDepth - 0.02f); ApplyCurrentLayout(); }, ButtonStyle.Normal, "depth-minus"),
                        new PanelButton("Redo", () => verdict = 2, ButtonStyle.Normal, "redo"),
                        new PanelButton("Looks right", () => { if (heightVerified && canAccept) verdict = 1; }, heightVerified && canAccept ? ButtonStyle.Primary : ButtonStyle.Normal, "accept"),
                    };
                    if (!heightVerified) buttons.Add(new PanelButton("Accept without touch", () => { if (canAccept) verdict = 3; }, ButtonStyle.Normal, "accept-unverified"));
                    if (!roomOk && !roomOverride) buttons.Add(new PanelButton("Continue anyway", () => { roomOverride = true; m_Logger.LogSessionEvent("RoomFitOverride", roomMsg); }, ButtonStyle.Normal, "room-override"));
                    m_Panel.Show("Check the calibration (experimenter)",
                        (heightVerified ? "" : "<color=#ffb040><b>Height not confirmed yet.</b></color> ") +
                        $"The mugs should stand ON the real table (not floating, not sunk in) in a straight line parallel to the edge, the blue oval just inside the near edge.\n" +
                        (heightNote.Length > 0 ? $"<b>{heightNote}</b>\n" : "") +
                        $"Table top: {surfaceY * 100f:0} cm above the floor, {(float.IsNaN(eyes) ? "?" : (eyes * 100f).ToString("0"))} cm below your eyes. " +
                        (m_Table.Data.method == "Fingertip" ? $"Edge touches {m_Table.Data.edgeSpan_m * 100f:0} cm apart, {m_Table.Data.heightDiff_m * 1000f:0} mm height difference. " : "") +
                        $"Offset {m_Table.Data.heightNudge_m * 1000f:+0;-0;0} mm.\n" +
                        $"<b>Orange line = the table's far edge ({m_Layout.TableDepth * 100f:0} cm from the near edge).</b> Move it onto the real far edge. " +
                        $"Space behind the table: <b>{(m_Table.Data.spaceBehind_m > 0f ? (m_Table.Data.spaceBehind_m * 100f).ToString("0") + " cm" : "not entered")}</b> (needs {m_Layout.SpaceNeededBehindTable(roomLayout) * 100f:0} cm for Alex's chair)." +
                        (roomMsg.Length > 0 ? $"\n<color={(roomOk ? "#ffd27a" : "#ff7070")}><b>{roomMsg}</b></color>" + (!roomOk ? (roomOverride ? " (continuing anyway)" : " Press Continue anyway to accept.") : "") : ""),
                        "", buttons.ToArray());
                    if (m_DebugAccept) { m_DebugAccept = false; verdict = 1; }
                    yield return null;
                }
                m_Layout.ShowFarEdgeMarker(false);
                if (verdict == 1 || verdict == 3)
                {
                    var rl = ScheduleGenerator.LayoutFor(m_Cfg ? m_Cfg : m_Protocol, PresenceCondition.AgentPresent);
                    bool fit = m_Layout.RoomFit(rl, m_Table.Data.spaceBehind_m, out string msg);
                    m_RoomFitWarning = msg.Length == 0 ? "" : msg + (!fit ? " Continued by the experimenter." : "");
                    m_Logger.LogSessionEvent("RoomFit", (fit ? "ok" : "insufficient") + $" depth_m={m_Layout.TableDepth:0.00} spaceBehind_m={m_Table.Data.spaceBehind_m:0.00} {msg}");
                    if (m_Logger.ParticipantMetadata != null) { m_Logger.ParticipantMetadata.roomFitWarning = m_RoomFitWarning; m_Logger.SetParticipantMetadata(m_Logger.ParticipantMetadata); }
                }
                if (verdict == 3) { m_Logger.LogSessionEvent("CalibrationHeightUnverified", captured.method); verdict = 1; }
                if (verdict == 1) { done = true; LogCalibration(captured.method); }
            }
            m_Recalibrating = false;
            m_Layout.SetTask(m_SessionOpen ? m_Task : StudyTask.Touch);
            ApplyCurrentLayout();
            Phase = midSession ? previousPhase : StudyPhase.Calibration;
        }

        TableCalibrationData m_DebugCalibration;
        bool m_DebugAccept;
#if UNITY_EDITOR
        Owner? m_DebugQuizTouch;

        /// <summary>Debug / test hook: answer the current Quick check question as if this mug had been touched.</summary>
        public void DebugQuizTouch(Owner mugOwner) { if (CurrentQuizAnswer.HasValue) m_DebugQuizTouch = mugOwner; }
#endif

        /// <summary>Debug / test hook: calibrate as if the controller lay at this pose, and accept it.</summary>
        public void DebugCalibrate(Vector3 nearEdgeCentre, float yawDeg)
        {
            m_DebugCalibration = new TableCalibrationData { position = nearEdgeCentre, yaw_deg = yawDeg, method = "Debug" };
            m_DebugAccept = true;
        }

        bool IsRightControllerTracked() => m_Effectors.ControllerTracked(StudyHand.Right);

        static readonly List<UnityEngine.XR.InputDevice> s_Devices = new List<UnityEngine.XR.InputDevice>();

        /// <summary>
        /// The right controller's GRIP pose (handle centre) read straight from the device, in world space. The rig's
        /// "Right Controller" object follows the pointer/aim pose (front tip) and falls back to the tracked hand when the
        /// controller rests, which put the table too high; the grip pose of a still controller does neither.
        /// </summary>
        bool TryGetRightGrip(out Pose pose) => TryGetRightGrip(out pose, out _);

        /// <summary>
        /// The right PHYSICAL controller's grip pose and its A button. Hand-tracking devices (Quest's hand interaction /
        /// aim profiles, which also report "controller" poses and a pinch "trigger") are skipped by characteristics and
        /// name, so a hand can never stand in for the controller.
        /// </summary>
        bool TryGetRightGrip(out Pose pose, out bool aPressed)
        {
            pose = default; aPressed = false;
            s_Devices.Clear();
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.Right |
                                                       InputDeviceCharacteristics.TrackedDevice | InputDeviceCharacteristics.HeldInHand, s_Devices);
            foreach (var d in s_Devices)
            {
                if ((d.characteristics & InputDeviceCharacteristics.HandTracking) != 0) continue;
                if (d.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 || d.name.IndexOf("aim", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (!d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) || !tracked) continue;
                if (!d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out var p) ||
                    !d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out var q)) continue;
                d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out aPressed);
                var space = m_RightController ? m_RightController.parent : null;   // Camera Offset = tracking space
                pose = space ? new Pose(space.TransformPoint(p), space.rotation * q) : new Pose(p, q);
                return true;
            }
            // Editor / no device: fall back to the rig transform.
            if (m_RightController && IsRightControllerTracked() && !Application.isMobilePlatform)
            {
                pose = new Pose(m_RightController.position, m_RightController.rotation);
                aPressed = m_Capture != null && m_Capture.IsPressed();
                return true;
            }
            return false;
        }

        void LogCalibration(string method)
        {
            m_CalibrationCount++;
            var d = m_Table.Data;
            if (m_SessionOpen)
            {
                m_Logger.WriteJsonOnce($"calibration_{m_CalibrationCount}.json", JsonUtility.ToJson(d, true), "Table calibration (near-edge centre, yaw).");
                m_Logger.LogSessionEvent("Calibrated", $"{method} pos={Csv.F(d.position.x)};{Csv.F(d.position.y)};{Csv.F(d.position.z)} yaw={Csv.F(d.yaw_deg)} nudge={Csv.F(d.heightNudge_m)} depth={Csv.F(m_Layout.TableDepth)}");
                m_Logger.Flush(true);
            }
        }

        PresenceCondition m_CurrentPresence = PresenceCondition.AgentAbsent;
        void ApplyCurrentLayout()
        {
            var cfg = m_Cfg ? m_Cfg : m_Protocol;
            var layout = ScheduleGenerator.LayoutFor(cfg, m_CurrentPresence);
            m_Layout.Apply(layout, m_Schedule != null ? m_Schedule.mugOrderIndex : 0);
            if (m_Recalibrating) m_Agent.SetPresent(false);
        }

        void ApplyPresence(PresenceCondition p, string context)
        {
            m_CurrentPresence = p;
            ApplyCurrentLayout();
            m_Logger.LogSessionEvent("AgentPresence", (p == PresenceCondition.AgentPresent ? "present" : "absent") + " (" + context + ")");
        }

        // ------------------------------------------------------------------- Training (participant)

        /// <summary>
        /// Practice, then the mugs: Welcome → how it works → practice with plain shapes (cube, ball, cylinder) in the
        /// mugs' places → the mugs and their owners (intro + recall check) → the study blocks. The shapes teach the
        /// movement without any ownership; the owned mugs are introduced right before the study.
        /// </summary>
        IEnumerator Training(ScheduledBlock training, bool first)
        {
            Phase = StudyPhase.Training;
            m_Task = StudyTask.PickPlace;
            m_Layout.SetTask(m_Task);
            ApplyPresence(training.presence, "practice");   // practice is always without the agent
            m_Layout.HandRest.Show(HandRestMarker.Visual.Idle);
            bool shapes = m_Cfg.practiceWithShapes;
            string hand = m_Cfg.HandName;
            string obj = shapes ? "object" : "mug";

            yield return Page("Welcome", "In this study you will pick up objects on the table in front of you and put them down on a white square.\nPress Next to continue.", "Next");
            ShowPracticeObjects(shapes);
            yield return Page("Your task",
                $"Each time, you will <b>pick up one {obj}</b> and <b>put it down on the white square</b> marked \"{m_Cfg.padLabel}\" in front of you.\nAn instruction above the {obj}s tells you which one.", "Next");
            yield return Page("How it works",
                $"1. Put your {hand} hand on the blue oval and keep it still.\n" +
                $"2. An instruction appears, for example: <b>\"{m_Cfg.CueCommand(training.trials[0])}\"</b>.\n" +
                $"3. With your {hand} hand, grab that {obj} and lift it.\n" +
                $"4. Put it down <b>inside the white square</b>, standing upright, and let go.\n" +
                $"5. Put your hand back on the oval. The {obj}s go back to their places by themselves.",
                "Next");
            yield return Page("Practice", $"Let's practise{(shapes ? " with a cube, a ball and a cylinder" : "")}. Use only your {hand} hand and grab the {obj} with your fingers - pointing at it does not work.\nWork as quickly as you can. During practice you will see whether you picked the right {obj}.", "Start practice");
            yield return RunBlock(training, (k, n) => $"Practice {k} of {n}");
            ShowPracticeObjects(false);
            if (Phase == StudyPhase.Faulted || Phase == StudyPhase.Aborted) yield break;
            // Instruction cards: placed from the participant's measured seated eye (median over practice), fixed for the session.
            if (m_EyeSamples.Count > 0)
            {
                var xs = m_EyeSamples.Select(v => v.x).OrderBy(v => v).ToList(); var ys = m_EyeSamples.Select(v => v.y).OrderBy(v => v).ToList(); var zs = m_EyeSamples.Select(v => v.z).OrderBy(v => v).ToList();
                var eye = new Vector3(xs[xs.Count / 2], ys[ys.Count / 2], zs[zs.Count / 2]);
                m_Layout.SetParticipantEye(eye);
                m_Logger.LogSessionEvent("CardPlacement", $"eye={Csv.F(eye.x)};{Csv.F(eye.y)};{Csv.F(eye.z)} samples={m_EyeSamples.Count} header={Csv.F(m_Layout.HeaderCardPose.position.x)};{Csv.F(m_Layout.HeaderCardPose.position.y)};{Csv.F(m_Layout.HeaderCardPose.position.z)} scale={Csv.F(m_Layout.CardScale)}");
            }
            // The participant chooses their own mug (Alex still hidden); the other two roles are drawn at random.
            if (!m_MugAssigned) yield return ChooseMug();
            // After practice the agent shows as before: from the ownership introduction on, and in the first block's
            // condition until that block starts.
            m_CurrentPresence = m_Schedule.blocks.Count > 0 ? m_Schedule.blocks[0].presence : training.presence;
            if (!first) ApplyCurrentLayout();
            if (Phase == StudyPhase.Faulted || Phase == StudyPhase.Aborted) yield break;

            if (first)
            {
                yield return Page("Practice complete", shapes
                    ? "Well done! Now the shapes are replaced by three mugs. Next you will learn whose mug is whose."
                    : "Well done! Next you will learn whose mug is whose.", "Next");
                // Mugs are locked in place (not grabbable, no physics) for the introduction and the touch check,
                // so touching one can't pick it up or knock it over. Hover glow shows which mug the hand is on.
                SetMugsLockedForQuiz(true);
                yield return OwnershipIntro();
                bool allCorrect = true;
                yield return RecallQuiz(r => allCorrect = r);   // a wrong answer shows the right mug; nothing is repeated
                m_Logger.LogSessionEvent("OwnershipCheck", allCorrect ? "all correct" : "some wrong");
                SetMugsLockedForQuiz(false);
                ApplyCurrentLayout();
            }
            yield return Page("Ready",
                $"The study starts next. Now the instruction names a mug by its owner: <b>\"{m_Cfg.CueCommand(Owner.Owned)}\"</b>, <b>\"{m_Cfg.CueCommand(Owner.AgentOwned)}\"</b> or <b>\"{m_Cfg.CueCommand(Owner.Neutral)}\"</b>.\n" +
                $"Pick up that mug, put it down inside the white square and let go, then return your hand to the oval. Be as quick as you can. There is no right/wrong feedback from now on.", "Continue");
        }

        void SetMugsLockedForQuiz(bool locked)
        {
            m_Layout.SetTask(locked ? StudyTask.Touch : StudyTask.PickPlace);
            if (locked) m_Layout.ResetMugsToSlots();
            m_Contacts.hoverEnabled = locked && m_Cfg.hoverHighlight;
            m_Contacts.ResetState();
        }

        /// <summary>Swaps the mugs for the practice shapes (same slots, colliders and physics) or back to the mugs.</summary>
        void ShowPracticeObjects(bool shapes)
        {
            foreach (var mug in m_Layout.Mugs)
            {
                if (shapes) mug.ShowPracticeShape(m_Cfg.PracticeShapeFor(mug.Owner));
                else mug.ApplyIdentity(m_Cfg.Visual(mug.IdentityKey));
            }
            m_Logger?.LogSessionEvent("PracticeObjects", shapes ? "shapes: " + PracticeObjectsDescription() : "mugs");
        }

        string PracticeObjectsDescription()
        {
            if (!m_Cfg.practiceWithShapes) return "mugs";
            var parts = new List<string>();
            foreach (var s in m_Cfg.practiceShapes) parts.Add($"{s.shapeName} in the {s.slotOwner} slot");
            return string.Join("; ", parts);
        }

        // ------------------------------------------------------------------- Mug choice

        long m_SessionSeed;
        bool m_MugAssigned;
        MugAssignmentRecord m_RestoreAssignment;
        string m_RoomFitWarning = "";
#if UNITY_EDITOR
        StudyMug m_DebugChoice;
#endif
        const float ChooseHold_s = 0.6f, ConfirmHold_s = 0.8f;

        /// <summary>True while the participant is choosing their mug (for the simulator).</summary>
        public bool AwaitingMugChoice { get; private set; }

#if UNITY_EDITOR
        /// <summary>Editor-only test hook: choose and confirm the mug with this name (or, if null, by index) as if touched twice.</summary>
        public void DebugChooseMug(int index, string mugName = null)
        {
            var mugs = m_Layout.Mugs;
            if (!AwaitingMugChoice || mugs == null || mugs.Length == 0) return;
            m_DebugChoice = !string.IsNullOrEmpty(mugName) ? System.Array.Find(mugs, m => m && m.DisplayName == mugName) : null;
            if (!m_DebugChoice) m_DebugChoice = mugs[((index % mugs.Length) + mugs.Length) % mugs.Length];
        }

        /// <summary>Editor-only test hook: run a step without the mug choice (guard test).</summary>
        public IEnumerator DebugRunWithoutAssignment(string step) =>
            step == "briefing" ? OwnershipIntro() : step == "quiz" ? RecallQuiz(_ => { }) : BlockIntro(m_Schedule.blocks[0]);
#endif

        /// <summary>
        /// "Pick the mug you'd like to be yours": touch and hold a mug (it lights up), then confirm by taking the hand
        /// away and touching and holding the same mug again; touching another mug changes the choice. The mugs are
        /// locked in their slots (not grabbable), so nothing can be knocked over. Then the chosen mug becomes Owned and
        /// the other two get Neutral / AgentOwned from a dedicated seeded RNG. After an app restart the saved choice of
        /// this participant is restored instead.
        /// </summary>
        IEnumerator ChooseMug()
        {
            SetMugsLockedForQuiz(true);
            var rec = m_RestoreAssignment;
            if (rec != null)
            {
                ApplyAssignment(rec, true);
                var mine = m_Layout.MugFor(Owner.Owned);
                if (mine) mine.SetCue(true, Color.white, 1.2f);
                yield return Page("Your mug", $"Welcome back. You chose the {(mine ? mine.DisplayName : rec.chosenMugName)} as your mug (lit up). It stays your mug.", "Next");
                if (mine) mine.SetCue(false, m_Cfg.cueColor, m_Cfg.cueIntensity);
                SetMugsLockedForQuiz(false);
                yield break;
            }

            AwaitingMugChoice = true;
            StudyMug candidate = null, holding = null;
            bool armed = false;
            float holdStart = 0f;
            bool confirmed = false;
            m_Logger.LogSessionEvent("MugChoiceStarted");
            while (!confirmed)
            {
                if (!m_Recalibrating)
                {
                    if (candidate == null)
                        m_Panel.Show("Your mug", "Pick the mug you'd like to be yours. Touch and hold it.", "Touch and hold a mug");
                    else
                        m_Panel.Show("This is your mug. Keep it?",
                            $"The {candidate.DisplayName} is lit up.\nTo keep it, take your hand away, then touch and hold it again.\nTo choose another mug instead, touch and hold that one.",
                            "Touch and hold to confirm or change");
#if UNITY_EDITOR
                    if (m_DebugChoice) { candidate = m_DebugChoice; m_DebugChoice = null; confirmed = true; break; }
#endif
                    var touching = MugTouchedByDesignatedHand();
                    if (!armed) { if (!touching) armed = true; }
                    else if (touching != holding) { holding = touching; holdStart = Time.unscaledTime; }
                    else if (holding && Time.unscaledTime - holdStart >= (holding == candidate ? ConfirmHold_s : ChooseHold_s))
                    {
                        if (holding == candidate) confirmed = true;
                        else
                        {
                            if (candidate) candidate.SetCue(false, m_Cfg.cueColor, m_Cfg.cueIntensity);
                            candidate = holding;
                            candidate.SetCue(true, Color.white, 1.2f);
                            m_Feedback?.Button();
                            m_Logger.LogSessionEvent("MugCandidate", $"{candidate.DisplayName} slot={m_Layout.SlotNameOf(candidate)}");
                        }
                        armed = false; holding = null;   // the hand must leave the mugs before the next answer
                    }
                }
                yield return null;
            }
            AwaitingMugChoice = false;
            if (candidate) candidate.SetCue(false, m_Cfg.cueColor, m_Cfg.cueIntensity);
            m_Feedback?.Correct();

            // Random roles for the other two mugs (slot order), from the dedicated assignment RNG.
            long aSeed = MugAssigner.SeedFor(m_SessionSeed);
            var others = new List<StudyMug>();
            foreach (var m in m_Layout.Mugs) if (m != candidate) others.Add(m);
            others.Sort((a, b) => m_Layout.SlotIndexOf(a).CompareTo(m_Layout.SlotIndexOf(b)));
            var roles = MugAssigner.Assign(aSeed, candidate, others);
            var newRec = new MugAssignmentRecord
            {
                participantId = m_ParticipantId, pid = ScheduleGenerator.ParticipantNumber(m_ParticipantId), sessionId = m_SessionId,
                assignmentSeed = aSeed, selectionTimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                selectionTime_s = MonotonicClock.Now, restored = false,
            };
            foreach (var kv in roles)
                newRec.assignment.Add(new MugRoleEntry { role = kv.Value.ToString(), mugKey = kv.Key.IdentityKey.ToString(), mugName = kv.Key.DisplayName });
            ApplyAssignment(newRec, false);
            SetMugsLockedForQuiz(false);
            yield return Wait(0.4f);
        }

        /// <summary>Gives each mug object its role (look and slot unchanged) and records the assignment everywhere.</summary>
        void ApplyAssignment(MugAssignmentRecord rec, bool restored)
        {
            if (restored)
            {
                rec.restoredFromSession = rec.sessionId;
                rec.sessionId = m_SessionId;
                rec.restored = true;
                rec.trials = new List<TrialTrace>();
            }
            foreach (var mug in m_Layout.Mugs)
            {
                var e = rec.assignment.Find(x => x.mugKey == mug.IdentityKey.ToString());
                if (e == null || !Enum.TryParse(e.role, out Owner role)) continue;
                mug.AssignRole(role, m_Cfg.Visual(role).label);
                e.mugName = mug.DisplayName;
                e.slotIndex = m_Layout.SlotIndexOf(mug);
                e.slot = m_Layout.SlotNameOf(mug);
            }
            rec.assignment.Sort((a, b) => a.slotIndex.CompareTo(b.slotIndex));
            var owned = rec.Entry(Owner.Owned);
            rec.chosenMugName = owned?.mugName ?? "";
            rec.chosenMugSlot = owned?.slot ?? "";
            rec.chosenMugSlotIndex = owned?.slotIndex ?? -1;
            rec.buildVersion = Application.version;
            rec.roomFitWarning = m_RoomFitWarning;
            rec.ambientSeed = AgentAmbientMovement.SeedFor(rec.pid);
            rec.buildInfo = LoadBuildInfo();
            m_MugAssigned = true;

            // Trials target the slot where the mug with that role stands (the role sequence itself is unchanged).
            ScheduleGenerator.ResolveTargetSlots(m_Schedule, o => m_Layout.SlotIndexOf(m_Layout.MugFor(o)), i => m_Layout.Current ? m_Layout.Current.slots[i].slotName : i.ToString());
            m_Logger.WriteFileReplace("schedule.json", JsonUtility.ToJson(m_Schedule, true), "Generated schedule (reproducible from the seed); experimental target slots resolved after the mug choice.");
            m_Logger.WriteFileReplace("schedule.csv", m_Schedule.ToCsv(), "Generated schedule, one row per planned trial; experimental target slots resolved after the mug choice.");
            m_Logger.SetParticipantMetadata(rec);
            MugAssigner.SaveRecovery(SessionWriter.SessionsRoot(Application.persistentDataPath), rec);
            string table = string.Join("; ", rec.assignment.ConvertAll(x => $"{x.role}={x.mugName}@{x.slot}"));
            m_Logger.LogSessionEvent(restored ? "MugAssignmentRestored" : "MugChosen", $"{table} seed={rec.assignmentSeed}");
            m_Logger.Flush(true);
        }

        readonly List<Vector3> m_EyeSamples = new List<Vector3>();

        /// <summary>Measures the agent's rendered silhouette once he is seated (for the card clearance; same for both conditions).</summary>
        IEnumerator MeasureAgentSoon()
        {
            for (int i = 0; i < 6; i++) yield return null;
            m_Layout.MeasureAgentBounds();
            m_Logger.LogSessionEvent("CardPlacement", $"agent measured; header={Csv.F(m_Layout.HeaderCardPose.position.x)};{Csv.F(m_Layout.HeaderCardPose.position.y)};{Csv.F(m_Layout.HeaderCardPose.position.z)} scale={Csv.F(m_Layout.CardScale)}");
        }

        IEnumerator OwnershipIntro()
        {
            if (!RequireAssignment("the ownership briefing")) yield break;
            // The agent is introduced here even if the first block is agent-absent.
            m_Agent.SetPresent(true);
            StartCoroutine(MeasureAgentSoon());
            m_Logger.LogSessionEvent("AgentPresence", "present (ownership intro)");
            var order = new[] { Owner.Owned, Owner.AgentOwned, Owner.Neutral };
            foreach (var o in order)
            {
                var mug = m_Layout.MugFor(o);
                if (!mug || !mug.RoleAssigned) { RequireAssignment("the ownership briefing"); yield break; }
                var v = m_Cfg.Visual(mug.IdentityKey);   // the look and name of the mug that has this role
                string whose = o == Owner.Owned ? "is YOUR mug" : o == Owner.AgentOwned ? $"belongs to {m_Cfg.agentName}, who is sitting across the table" : "belongs to no one";
                if (mug) mug.SetCue(true, Color.Lerp(v.color, Color.white, 0.3f), 1.2f);
                yield return Page("Whose mug is whose?", $"The {mug.DisplayName.ToUpperInvariant()} {whose}.", "Next");
                if (mug) mug.SetCue(false, m_Cfg.cueColor, m_Cfg.cueIntensity);
            }
            yield return Page("Whose mug is whose?", "You may pick up every mug during the study, no matter whose it is.", "Next");
        }

        /// <summary>
        /// Ownership check: the participant answers only by touching and holding the mug ("Touch YOUR mug") - the same
        /// action as the task; there are no answer buttons. A wrong answer shows which mug it is and the check moves on
        /// (no repeat).
        /// </summary>
        IEnumerator RecallQuiz(Action<bool> result)
        {
            if (!RequireAssignment("the Quick check")) yield break;
            m_RecallAttempts++;
            bool all = true;
            var order = new[] { Owner.Owned, Owner.AgentOwned, Owner.Neutral };
            for (int q = 0; q < order.Length; q++)
            {
                var o = order[q];
                var v = m_Cfg.Visual(o);
                Owner? answer = null;
                CurrentQuizAnswer = o;
                string ask = o == Owner.Owned ? "Touch YOUR mug." : o == Owner.AgentOwned ? $"Touch {m_Cfg.agentName}'s mug." : "Touch the mug that belongs to no one.";
                ask += $"\nUse your {m_Cfg.HandName} hand and hold your fingers on the mug for a moment. Just touch it - don't pick it up.";
                // A mug counts only when the designated hand stays on it for a moment, and only after the hand has
                // first been off every mug (so a hand still on the last answer, or a brush in passing, never answers).
                bool armed = false;
                StudyMug holding = null;
                float holdStart = 0f;
                while (!answer.HasValue)
                {
                    if (!m_Recalibrating)
                    {
                        m_Panel.Show("Quick check", ask, $"Question {q + 1} of 3  ·  touch the mug to answer");
#if UNITY_EDITOR
                        if (m_DebugQuizTouch.HasValue) { answer = m_DebugQuizTouch; m_DebugQuizTouch = null; break; }
#endif
                        var touching = MugTouchedByDesignatedHand();
                        if (!armed) { if (!touching) armed = true; }
                        else if (touching != holding) { holding = touching; holdStart = Time.unscaledTime; }
                        else if (holding && Time.unscaledTime - holdStart >= QuizTouchHold_s) answer = holding.Owner;
                    }
                    yield return null;
                }
                CurrentQuizAnswer = null;
                m_Logger.LogRecall(m_RecallAttempts, v.label, o, answer.Value);
                if (answer.Value != o)
                {
                    all = false;
                    m_Feedback?.Incorrect();
                    string correct = o == Owner.Owned ? "YOUR mug" : o == Owner.AgentOwned ? $"{m_Cfg.agentName}'s mug" : "the mug that belongs to no one";
                    var mug = m_Layout.MugFor(o);
                    var look = mug ? m_Cfg.Visual(mug.IdentityKey) : v;
                    if (mug) mug.SetCue(true, Color.Lerp(look.color, Color.white, 0.3f), 1.2f);
                    yield return Page("Not quite", $"{correct.Substring(0, 1).ToUpperInvariant() + correct.Substring(1)} is the {(mug ? mug.DisplayName : v.Describe())} (lit up now).", "OK");
                    if (mug) mug.SetCue(false, m_Cfg.cueColor, m_Cfg.cueIntensity);
                    continue;
                }
                m_Feedback?.Correct();
                yield return Wait(0.6f);
            }
            m_Logger.Flush(true);
            result(all);
        }

        const float QuizTouchHold_s = 0.25f;

        /// <summary>The mug the designated hand's fingertips (or controller tip) are on, if exactly one; else null.</summary>
        StudyMug MugTouchedByDesignatedHand()
        {
            StudyMug best = null;
            float bestD = m_Cfg.contactPadding_m + 0.005f;
            foreach (var e in m_Effectors.Active)
            {
                if (!e.tracked || e.hand != m_Cfg.responseHand) continue;
                foreach (var mug in m_Layout.Mugs)
                    foreach (var p in e.contactPoints)
                    {
                        float d = mug.DistanceTo(p);
                        if (d <= bestD) { bestD = d; best = mug; }
                    }
            }
            return best;
        }

        /// <summary>Horizontal (x, z) distance from a point to the nearest mug, the square or the oval.</summary>
        float HorizontalDistanceToStudyObjects(Vector3 p)
        {
            float best = float.PositiveInfinity;
            void Check(Transform t) { if (t) best = Mathf.Min(best, new Vector2(t.position.x - p.x, t.position.z - p.z).magnitude); }
            foreach (var m in m_Layout.Mugs) Check(m ? m.transform : null);
            Check(m_Layout.Pad ? m_Layout.Pad.transform : null);
            Check(m_Layout.HandRest ? m_Layout.HandRest.transform : null);
            return best;
        }

        static IEnumerator Wait(float seconds)
        {
            float t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < seconds) yield return null;
        }

        /// <summary>
        /// One instruction at a time. Continue by resting the hand on the blue oval for a second (always within
        /// reach) or by pressing the button with a ray. The hand must leave the oval first, so a resting hand
        /// never skips a page by accident.
        /// </summary>
        IEnumerator Page(string title, string body, string button)
        {
            bool next = false;
            bool armed = !HandOnOval();
            float holdStart = -1f;
            const float hold = 1.0f;
            while (!next)
            {
                bool on = HandOnOval();
                if (!on) { armed = true; holdStart = -1f; }
                else if (armed)
                {
                    if (holdStart < 0f) holdStart = Time.unscaledTime;
                    if (Time.unscaledTime - holdStart >= hold) next = true;
                }
                if (!m_Recalibrating)
                {
                    m_Layout.HandRest.Show(on && armed ? HandRestMarker.Visual.Ready : HandRestMarker.Visual.Idle);
                    string hint = on && armed ? "Keep your hand on the oval..." : $"Rest your hand on the blue oval (or press {button}) to continue";
                    m_Panel.Show(title, body, (ProgressForPhase().Length > 0 ? ProgressForPhase() + "  ·  " : "") + hint,
                        new PanelButton(button, () => next = true, ButtonStyle.Primary, "next"));
                }
                yield return null;
            }
            m_Feedback?.Button();
            m_Layout.HandRest.Show(HandRestMarker.Visual.Idle);
        }

        bool HandOnOval()
        {
            if (m_Cfg == null || m_Effectors == null) return false;
            var e = m_Effectors.ResponseEffector(m_Cfg.responseHand);
            if (e == null) return false;
            m_Layout.HandRest.Measure(e.restPoint, out float d, out float h);
            return d <= m_Cfg.restRadius_m && h <= m_Cfg.restMaxHeight_m;
        }

        string ProgressForPhase() => Phase == StudyPhase.Training ? "Training" : Phase == StudyPhase.Block || Phase == StudyPhase.BlockIntro ? $"Block {m_BlockNumber} of {m_Schedule?.blocks.Count}" : "";

        // ------------------------------------------------------------------- Blocks

        IEnumerator BlockIntro(ScheduledBlock block)
        {
            if (!RequireAssignment("the experimental trials")) yield break;
            Phase = StudyPhase.BlockIntro;
            m_Task = block.trials[0].task;
            m_Layout.SetTask(m_Task);
            ApplyPresence(block.presence, block.blockId);
            // Identical wording in both conditions.
            yield return Page($"Part {m_BlockNumber} of {m_Schedule.blocks.Count}",
                $"Rest your {m_Cfg.HandName} hand on the blue oval. When the instruction appears (\"{m_Cfg.CueCommand(Owner.Owned)}\", …), pick up that mug, put it down inside the white square and let go, then return to the oval. Be as quick as you can.\nPress Start when you are ready.", "Start");
            m_Logger.LogSessionEvent("BlockStarted", block.blockId);
        }

        IEnumerator RunBlock(ScheduledBlock block, Func<int, int, string> progress)
        {
            if (!block.training) Phase = StudyPhase.Block;
            // The agent holds one calm, neutral state for the whole block (never triggered by trial events in between).
            if (!block.training) m_Agent.BeginBlock();
            yield return m_Trials.RunBlock(block, progress);
            if (!block.training) m_Agent.EndBlock();
            if (m_Trials.Faulted) { EnterFault(m_Logger.LastError); yield break; }
            m_Logger.LogSessionEvent(block.training ? "TrainingFinished" : "BlockFinished", block.blockId);
            m_Logger.Flush(true);
            if (!block.training) m_Logger.WriteWorkbook();   // keep the filled data workbook current after every block
        }

        IEnumerator Break()
        {
            Phase = StudyPhase.Break;
            yield return Page("Break", "Take a short break. Press Continue when you are ready for the next part.", "Continue");
        }

        // ------------------------------------------------------------------- End / abort / faults

        void End(string status)
        {
            Phase = status == "Completed" ? StudyPhase.End : StudyPhase.Aborted;
            if (!m_SessionOpen) return;
            m_Logger.LogSessionEvent("SessionEnded", status);
            m_Logger.Flush(true);
            m_EndSummary = m_Logger.Summary();
            m_EndRows = m_Logger.Individual.Count;
            m_EndFolder = m_Logger.SessionDirectory;
            m_EndWorkbook = m_Logger.WorkbookFileName;
            m_Logger.Close(status);   // also writes the filled data workbook
            // A finished (completed or aborted) session can never be resumed: its saved mug choice is deleted.
            MugAssigner.ClearRecovery(SessionWriter.SessionsRoot(Application.persistentDataPath), m_ParticipantId, m_SessionId);
            m_EndWorkbookError = m_Logger.LastWorkbookError;
            m_SessionOpen = false;
            foreach (var m in m_Layout.Mugs) m.SetCue(false, m_Cfg.cueColor, 0f);
            m_Agent.SetPresent(false);
            m_Layout.HandRest.Show(HandRestMarker.Visual.Hidden);
            ShowEndPage(status);
        }

        List<SummaryMeasurement> m_EndSummary = new List<SummaryMeasurement>();
        int m_EndRows;
        string m_EndFolder = "", m_EndWorkbook = "", m_EndWorkbookError = "";

        void ShowEndPage(string status)
        {
            m_Panel.Show(status == "Completed" ? "Thank you!" : "Session ended",
                status == "Completed" ? "You have finished the study. Please take off the headset when the researcher tells you." : "The session has ended. Thank you.",
                "", new PanelButton("Data summary (experimenter)", () => ShowDataSummary(status), ButtonStyle.Normal, "data-summary"));
        }

        /// <summary>Experimenter view of the data workbook's Summary rows for this session (one per agent condition).</summary>
        void ShowDataSummary(string status)
        {
            string F(double? v, string fmt) => v.HasValue ? v.Value.ToString(fmt, CultureInfo.InvariantCulture) : "-";
            var sb = new StringBuilder();
            sb.AppendLine($"<b>Individual Measurements:</b> {m_EndRows} experimental trials");
            foreach (var s in m_EndSummary)
                sb.AppendLine($"<b>PID {s.PID} · agent {(s.agent_cond == 1 ? "on" : "off")}</b> ({s.handedness}): trials {s.total_trials}, misses {F(s.total_miss, "0")}, wrong picks {F(s.total_wrong_pick, "0")}\n" +
                              $"   initiation {F(s.mean_initiation, "0.000")} s · execution {F(s.mean_execution, "0.000")} s · RT {F(s.mean_RT, "0.000")} s · duration {F(s.total_duration, "0.0")} s\n" +
                              $"   placement error {F(s.mean_error * 100, "0.0")} cm (SD {F(s.sd_error * 100, "0.0")} cm)");
            if (m_EndSummary.Count == 0) sb.AppendLine("No experimental trials were recorded.");
            sb.Append(m_EndWorkbookError.Length == 0 ? $"Saved: {m_EndWorkbook}, individual_measurements.csv, summary.csv" : $"<color=#ffb040>Workbook not written ({m_EndWorkbookError}); the CSV files hold the same data.</color>");
            m_Panel.Show("Data summary (experimenter)", sb.ToString(), m_EndFolder,
                new PanelButton("Back", () => ShowEndPage(status), ButtonStyle.Normal, "back"));
        }

        void EnterFault(string error)
        {
            if (Phase == StudyPhase.Faulted) return;
            Phase = StudyPhase.Faulted;
            if (m_Flow != null) StopCoroutine(m_Flow);
            m_Panel.Show("Please wait", "Please wait for the researcher.", "");
            m_LastOutcome = "LOGGING FAULT: " + error;
        }

        void OnLoggingFailed(string error)
        {
            m_Trials.RequestPause(FaultReason.LoggingFailure, error);
            EnterFault(error);
        }

        void OnApplicationQuit()
        {
            if (m_SessionOpen) { m_Logger.LogSessionEvent("ApplicationQuit"); m_Logger.Close("Interrupted"); m_SessionOpen = false; }
        }

        // ------------------------------------------------------------------- Experimenter actions

        public void PauseTrials() { m_Trials.RequestPause(FaultReason.ResearcherPause, "experimenter"); m_Logger.LogSessionEvent("ExperimenterPause"); }
        public void ResumeTrials() { m_Trials.Resume(); m_Logger.LogSessionEvent("ExperimenterResume"); }
        public void SkipTrial() { m_Trials.Skip(); m_Logger.LogSessionEvent("ExperimenterSkip"); }

        public void Recalibrate()
        {
            if (Phase == StudyPhase.Setup || Phase == StudyPhase.End || Phase == StudyPhase.Aborted) return;
            if (Phase == StudyPhase.Calibration) return;
            StartCoroutine(RecalibrateRoutine());
        }

        IEnumerator RecalibrateRoutine()
        {
            bool wasRunning = m_Trials.Running;
            if (wasRunning) m_Trials.RequestPause(FaultReason.ResearcherPause, "recalibration");
            m_Trials.SuppressPausePanel = true;
            yield return Calibration(true);
            m_Trials.SuppressPausePanel = false;
            if (wasRunning) m_Trials.Resume();
        }

        public void Abort()
        {
            if (!m_SessionOpen) return;
            m_Trials.RequestPause(FaultReason.OperatorAbort, "experimenter");
            if (m_Flow != null) StopCoroutine(m_Flow);
            End("Aborted");
        }

        public string StatusLine
        {
            get
            {
                var sb = new StringBuilder(Phase.ToString());
                if (m_Trials.Running) sb.Append($"  ·  {m_Trials.CurrentPlanned?.blockId} trial {m_Trials.BlockTrialIndex + 1}/{m_Trials.BlockTrialCount}  ·  {m_Trials.State}");
                var man = m_Logger.Manifest;
                if (man != null) sb.Append($"  ·  valid {man.validTrials}, invalid {man.invalidAttempts}");
                return sb.ToString();
            }
        }

        public string StatusDetail
        {
            get
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Session {(m_SessionId.Length > 0 ? m_SessionId : "(not started)")}");
                if (m_Schedule != null) sb.AppendLine($"Order {m_Schedule.conditionOrder}, mugs {m_Schedule.mugOrderLabel}, seed {m_Schedule.seed}");
                if (m_Trials.Paused) sb.AppendLine($"<color=#ffb040>Paused: {m_Trials.PauseReason}</color>");
                if (m_LastOutcome.Length > 0) sb.AppendLine("Last: " + m_LastOutcome);
                if (m_Logger.Manifest != null) sb.Append("Data: " + m_Logger.SessionDirectory);
                return sb.ToString();
            }
        }
    }
}
