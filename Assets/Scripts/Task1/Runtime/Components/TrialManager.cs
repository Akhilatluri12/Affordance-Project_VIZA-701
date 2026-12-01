using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace XRStudy.Task1
{
    /// <summary>
    /// Runs a block of planned trials through the <see cref="TrialStateMachine"/> (the sole owner of trial state,
    /// cue timing and outcomes). This component feeds it frames and contacts, shows instructions and feedback,
    /// paces trials and recovers from tracking/focus loss. Every planned trial runs exactly once; an invalid attempt
    /// is logged with its outcome and the block moves on (no repeats).
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class TrialManager : MonoBehaviour, ITrialSink
    {
        [SerializeField] LayoutController m_Layout;
        [SerializeField] EffectorTracker m_Effectors;
        [SerializeField] ContactDetector m_Contacts;
        [SerializeField] FeedbackPlayer m_Feedback;
        [SerializeField] StudyPanel m_Panel;
        [SerializeField] DataLogger m_Logger;
        [SerializeField] XRInteractionManager m_InteractionManager;
        [SerializeField] CueDisplay m_CueDisplay;

        ProtocolConfig m_Cfg;
        TrialStateMachine m_Machine;
        FaultReason? m_PauseReason;
        bool m_ResumeRequested;
        bool m_SkipAfterResume;
        string m_Progress = "";
        double m_AwaitStartSince;
        bool m_IdlePromptShown;
        readonly List<TrialRecord> m_BlockRecords = new List<TrialRecord>();

        public TrialState State => m_Machine?.State ?? TrialState.Idle;
        public bool Running { get; private set; }
        public bool Paused => State == TrialState.Paused;
        public bool Faulted => State == TrialState.Faulted || (m_Logger && m_Logger.Failed);
        public string PauseReason => m_PauseReason?.ToString() ?? "";
        public bool InTimedState => m_Machine != null && m_Machine.InTimedState;
        public PlannedTrial CurrentPlanned => m_Machine?.Current?.planned;
        public TrialRecord CurrentRecord => m_Machine?.Current;
        public int BlockTrialIndex { get; private set; }
        public int BlockTrialCount { get; private set; }
        public IReadOnlyList<TrialRecord> BlockRecords => m_BlockRecords;
        public bool IgnoreFocus { get; set; }
        /// <summary>Set while another screen (recalibration) owns the panel during a pause.</summary>
        public bool SuppressPausePanel { get; set; }
        public event Action<TrialRecord> TrialCommitted;
        /// <summary>
        /// The participant's hand has rested on the oval and the foreperiod starts (the cue follows 0.8-1.5 s later).
        /// Used only to restart the agent's fixed idle sequence, so it is the same in every trial.
        /// </summary>
        public event Action TrialReady;
        /// <summary>Cue onset and trial end (any outcome); used only to time the agent's fixed response-window segment.</summary>
        public event Action CueOnset, TrialEnded;
        /// <summary>The trial's pick (first grab after the cue, which defines current_mug): mug, trial record, session time.</summary>
        public event Action<StudyMug, TrialRecord, double> MugPicked;

        public void Configure(LayoutController layout, EffectorTracker effectors, ContactDetector contacts, FeedbackPlayer feedback,
            StudyPanel panel, DataLogger logger)
        {
            m_Layout = layout; m_Effectors = effectors; m_Contacts = contacts; m_Feedback = feedback; m_Panel = panel; m_Logger = logger;
        }

        public void ConfigureInteraction(XRInteractionManager manager) => m_InteractionManager = manager;
        public void ConfigureCue(CueDisplay cue) => m_CueDisplay = cue;

        public void Initialize(ProtocolConfig frozenConfig, long seed)
        {
            m_Cfg = frozenConfig;
            // Foreperiods use their own stream derived from the saved seed (reproducible, independent of the schedule).
            m_Machine = new TrialStateMachine(m_Cfg, this, new StudyRng(seed ^ 0x5DEECE66DL), m_Logger.NextEventId);
            m_Logger.CurrentAttemptId = () => m_Machine?.Current?.attemptId ?? "";
            m_Logger.InTimedState = () => m_Machine != null && m_Machine.InTimedState;
            m_Layout.HandRest.SetWindow(m_Cfg.speedWindow_s);
            m_Contacts.Apply(m_Cfg);
            m_Contacts.Contacted -= OnContact;
            m_Contacts.Contacted += OnContact;
            m_Machine.DeselectRequested += reason => { m_Logger.LogSessionEvent("DeselectRequested", reason); CancelAllSelections(); };
            foreach (var mug in m_Layout.Mugs)
            {
                var bridge = mug.GetComponent<GrabEventBridge>();
                if (bridge) { bridge.Receiver = this; bridge.DesignatedHand = m_Cfg.responseHand; }
                var filter = mug.GetComponent<DesignatedHandSelectFilter>();
                if (filter) filter.designatedHand = m_Cfg.responseHand;
            }
        }

        // ---------------------------------------------------------------- pick & place events

        public void HandleSelectEntered(StudyMug mug, bool designated, string interactor, long key)
        {
            m_Feedback?.Contact(EffectorIdFromInteractor(interactor));
            if (Running && m_Machine?.Current != null)
            {
                double t = MonotonicClock.Now; int frame = Time.frameCount;
                var rec = m_Machine.Current;
                m_Machine.OnSelectEntered(mug.Owner, mug.Label, designated, interactor, key, t, frame);
                // Listener-only notification of THE pick of this trial (the grab that set contactTime / current_mug).
                // Raised after the state machine has recorded it; listeners cannot change anything it measured.
                if (rec != null && rec.contactTime == t && rec.contactOwner == mug.Owner.ToString()) MugPicked?.Invoke(mug, rec, t);
            }
            else m_Logger?.LogSessionEvent("GrabOutsideTrial", interactor, mug.Label);
        }

        Pose? m_ReleasePose;   // designated hand/controller interactor at the latest release in the current trial (world)

        public void HandleSelectExited(StudyMug mug, bool designated, string interactor, bool canceled, long key, Transform interactorTransform = null)
        {
            if (Running && m_Machine?.Current != null && designated && !canceled)
            {
                if (interactorTransform) m_ReleasePose = new Pose(interactorTransform.position, interactorTransform.rotation);
                else
                {
                    var e = m_Effectors.ResponseEffector(m_Cfg.responseHand);   // debug simulator: no interactor transform
                    if (e != null) m_ReleasePose = new Pose(e.restPoint, m_Layout.Table.TablePose.rotation);
                }
            }
            if (Running && m_Machine?.Current != null)
                m_Machine.OnSelectExited(mug.Owner, mug.Label, designated, interactor, canceled, key, MonotonicClock.Now, Time.frameCount);
        }

        static string EffectorIdFromInteractor(string name)
        {
            string side = name.Contains("Left") ? "Left" : "Right";
            return side + (name.Contains("Controller") ? "Controller" : "Hand");
        }

        void CancelAllSelections()
        {
            if (!m_InteractionManager) return;
            foreach (var m in m_Layout.Mugs)
                if (m && m.IsSelected) m_InteractionManager.CancelInteractableSelection((UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)m.Grab);
        }

        /// <summary>Spec FR-05: no far/ray grabbing during pick & place trials (UI rays come back between blocks).</summary>
        void SetFarCasting(bool on)
        {
            foreach (var nf in FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                nf.enableFarCasting = on;
        }

        bool AnyMugSelected()
        {
            foreach (var m in m_Layout.Mugs) if (m && m.IsSelected) return true;
            return false;
        }

        /// <summary>Debug simulator only: injects a grab/release as if XRI had raised it.</summary>
        long m_DebugKey = long.MaxValue / 2;
        public void DebugSelect(StudyMug mug, bool entered)
        {
            if (entered) HandleSelectEntered(mug, true, "Sim/Right Hand", ++m_DebugKey);
            else HandleSelectExited(mug, true, "Sim/Right Hand", false, ++m_DebugKey);
        }

        void OnDestroy() { if (m_Contacts) m_Contacts.Contacted -= OnContact; }

        void OnContact(StudyMug mug, string effector, double t, int frame, long key)
        {
            bool pickPlace = m_Machine?.Current?.planned?.task == StudyTask.PickPlace;
            if (!pickPlace) m_Feedback?.Contact(effector);
            if (Running && m_Machine?.Current != null) m_Machine.OnContact(mug.Owner, mug.Label, effector, key, t, frame);
            else m_Logger?.LogSessionEvent("ContactOutsideTrial", effector, mug.Label);
        }

        // ---------------------------------------------------------------- pause / skip

        public void RequestPause(FaultReason reason, string detail = "")
        {
            if (m_Machine == null || !Running) return;
            if (m_Machine.State == TrialState.Faulted) return;
            if (m_Machine.State == TrialState.Paused && reason != FaultReason.LoggingFailure) return;
            m_PauseReason = reason;
            m_ResumeRequested = false;
            m_Machine.Fault(reason, MonotonicClock.Now, Time.frameCount, detail);
            SetAllCues(false);
        }

        public void Resume() { if (Paused) m_ResumeRequested = true; }

        /// <summary>Experimenter skip: closes the current attempt as OperatorSkip (not repeated).</summary>
        public void Skip()
        {
            if (m_Machine == null || !Running) return;
            if (Paused) { m_ResumeRequested = true; m_SkipAfterResume = true; return; }
            m_Machine.Fault(FaultReason.OperatorSkip, MonotonicClock.Now, Time.frameCount, "experimenter");
        }

        // ---------------------------------------------------------------- block

        public IEnumerator RunBlock(ScheduledBlock block, Func<int, int, string> progress)
        {
            Running = true;
            m_BlockRecords.Clear();
            bool pickPlace = block.trials.Count > 0 && block.trials[0].task == StudyTask.PickPlace;
            if (pickPlace) SetFarCasting(false);
            // No mug glows or lights up during trials (practice or study) unless configured; the owner command is the cue.
            m_Contacts.hoverEnabled = m_Cfg.hoverHighlight && (block.training ? m_Cfg.hoverHighlightInPractice : m_Cfg.hoverHighlightInStudyBlocks);
            m_Logger.LogSessionEvent("HoverHighlight", (m_Contacts.hoverEnabled ? "on" : "off") + " (" + block.blockId + ")");
            var queue = block.trials;
            int planned = queue.Count;

            for (int i = 0; i < queue.Count && !Faulted; i++)
            {
                var trial = queue[i];
                BlockTrialIndex = i;
                BlockTrialCount = planned;
                m_Progress = progress(i + 1, planned);
                TrialRecord finished = null;

                while (finished == null && !Faulted)
                {
                    yield return Prepare(trial);
                    if (Faulted) break;
                    m_ReleasePose = null;
                    m_Machine.Begin(trial, trial.plannedTrialId, MonotonicClock.Now, Time.frameCount);
                    if (m_SkipAfterResume)
                    {
                        m_SkipAfterResume = false;
                        m_Machine.Fault(FaultReason.OperatorSkip, MonotonicClock.Now, Time.frameCount, "experimenter");
                    }
                    Snapshot(m_Machine.Current);
                    m_AwaitStartSince = MonotonicClock.Now;
                    m_IdlePromptShown = false;

                    while (m_Machine.State != TrialState.Finished && m_Machine.State != TrialState.Paused && m_Machine.State != TrialState.Faulted)
                        yield return null;
                    if (Faulted) break;

                    var rec = m_Machine.Current;
                    bool closed = rec.outcome != TrialOutcome.None;
                    if (m_Machine.State == TrialState.Paused) yield return WaitForResume();
                    if (closed) finished = rec;
                }
                if (finished == null) break;

                yield return ShowFeedback(finished, block.training);

                float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < m_Cfg.interTrialInterval_s && !Faulted) yield return null;
            }
            SetAllCues(false);
            if (m_CueDisplay) m_CueDisplay.Hide();
            m_Contacts.hoverEnabled = m_Cfg.hoverHighlight;
            if (pickPlace)
            {
                yield return WaitForSafeDeselection();
                yield return ResetMugs(true);
                SetFarCasting(true);
            }
            Running = false;
            m_Layout.HandRest.Show(HandRestMarker.Visual.Waiting);
        }

        IEnumerator Prepare(PlannedTrial t)
        {
            SetAllCues(false);
            if (t.task == StudyTask.PickPlace)
            {
                yield return WaitForSafeDeselection();
                yield return ResetMugs(true);
            }
            else m_Layout.ResetMugsToSlots();
            // Never start a trial while a hand is still touching a mug.
            float waited = 0f;
            while (m_Contacts.AnyContact() && waited < 10f)
            {
                m_Panel.Show(TitleFor(t), "Please move your hand away from the mugs.", m_Progress);
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            m_Layout.HandRest.ClearHistory();
            m_Logger.LogSessionEvent("Prepared", $"{t.plannedTrialId} target={t.targetOwner} slot={t.targetSlotName}");
        }

        /// <summary>Reset only after the participant has let go; cancel through XRI as a last resort.</summary>
        IEnumerator WaitForSafeDeselection()
        {
            float waited = 0f;
            while (AnyMugSelected() && waited < 4f)
            {
                m_Panel.Show(m_Machine?.Current?.planned?.training == true ? "Practice" : "Study",
                    "Please put the mug down on the table.", m_Progress);
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (AnyMugSelected()) { m_Logger.LogSessionEvent("ForcedDeselect", "mug still held after 4 s"); CancelAllSelections(); }
        }

        /// <summary>Safe reset of all mugs to their slots (cancel selection, freeze, zero velocities, move, restore).</summary>
        IEnumerator ResetMugs(bool safe)
        {
            if (!safe) { m_Layout.ResetMugsToSlots(); yield break; }
            var routines = new List<Coroutine>();
            foreach (var m in m_Layout.Mugs)
                if (m) routines.Add(StartCoroutine(m.SafeReset(m_InteractionManager, m_Layout.SlotPoseOf(m))));
            foreach (var r in routines) yield return r;
        }

        IEnumerator WaitForResume()
        {
            while (true)
            {
                if (Faulted) yield break;
                bool auto = m_PauseReason.HasValue && OutcomeInfo.AutoResumes(m_PauseReason.Value);
                bool trackingOk = m_Effectors.HeadTracked && m_Effectors.ResponseEffector(m_Cfg.responseHand) != null;
                bool focusOk = Application.isFocused || IgnoreFocus;
                if (SuppressPausePanel) { }
                else if (m_PauseReason == FaultReason.TrackingLoss && !trackingOk)
                    m_Panel.Show("Paused", "We lost track of your hand.\nKeep both hands in view of the headset.", m_Progress);
                else if (m_PauseReason == FaultReason.ResearcherPause)
                    m_Panel.Show("Paused", "Please wait. The researcher will continue the study.", m_Progress);
                if ((auto && trackingOk && focusOk) || (m_ResumeRequested && focusOk)) break;
                yield return null;
            }
            m_ResumeRequested = false;
            m_Logger.LogSessionEvent("Resumed", PauseReason);
            m_PauseReason = null;
            m_Machine.ClearPause(MonotonicClock.Now, Time.frameCount);
        }

        IEnumerator ShowFeedback(TrialRecord r, bool training)
        {
            var target = m_Layout.MugFor(r.planned.targetOwner);
            StudyMug touched = null;
            if (!string.IsNullOrEmpty(r.contactOwner) && Enum.TryParse(r.contactOwner, out Owner o)) touched = m_Layout.MugFor(o);
            string title = TitleFor(r.planned);
            float hold = training ? m_Cfg.trainingFeedback_s : m_Cfg.neutralFeedback_s;
            switch (r.outcome)
            {
                case TrialOutcome.Success when training:
                    m_Feedback.Correct();
                    if (target && m_Cfg.HighlightTarget(true)) target.Flash(new Color(0.3f, 0.9f, 0.4f), hold);
                    m_Panel.Show(title, "Correct!", m_Progress);
                    break;
                case TrialOutcome.WrongTarget when training:
                    m_Feedback.Incorrect();
                    if (m_Cfg.HighlightTarget(true))
                    {
                        if (touched) touched.Flash(new Color(0.95f, 0.3f, 0.3f), hold);
                        if (target) target.Flash(m_Cfg.cueColor, hold);
                    }
                    m_Panel.Show(title, $"That was the {Describe(touched, r.planned)}.\nThe instruction was: {m_Cfg.CueCommand(r.planned)}.", m_Progress);
                    break;
                case TrialOutcome.ReleaseOutsidePad:
                case TrialOutcome.PlacementLeftPad:
                    m_Feedback.Incorrect();
                    m_Panel.Show(title, $"Put the {Thing(r.planned)} down inside the white square, standing upright.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.PlacementUnstableTimeout:
                case TrialOutcome.OutOfBoundsDrop:
                    m_Feedback.Incorrect();
                    m_Panel.Show(title, $"Set the {Thing(r.planned)} down gently and let go once it stands still on the square.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.TimeoutBeforeGrab:
                case TrialOutcome.TimeoutBeforePlacement:
                    m_Panel.Show(title, $"Time is up. When you see {CueWord}, pick up that {Thing(r.planned)} and put it on the square as quickly as you can.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.NonDesignatedSelection:
                    m_Feedback.Incorrect();
                    m_Panel.Show(title, $"Please use your {m_Cfg.HandName} hand.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.Success:
                case TrialOutcome.WrongTarget:
                    m_Feedback.Neutral();
                    m_Panel.Show(title, "Next", m_Progress);
                    break;
                case TrialOutcome.PrematureDeparture:
                case TrialOutcome.PrematureContact:
                    m_Feedback.Incorrect();
                    m_Panel.Show(title, $"Too early. Keep your hand on the oval until you see {CueWord}.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.TimeoutBeforeMovement:
                case TrialOutcome.TimeoutBeforeContact:
                    m_Panel.Show(title, $"Time is up. When you see {CueWord}, pick up that {Thing(r.planned)} as quickly as you can.", m_Progress);
                    hold = Mathf.Max(hold, 1.6f);
                    break;
                case TrialOutcome.TrackingLoss:
                case TrialOutcome.FocusLoss:
                case TrialOutcome.ResearcherPause:
                    m_Panel.Show(title, "Let's continue with the next one.", m_Progress);
                    hold = 1.2f;
                    break;
                default:
                    hold = 0.3f;
                    break;
            }
            float t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < hold) yield return null;
        }

        bool ShapesShown(PlannedTrial t) => t != null && t.training && m_Cfg.practiceWithShapes;
        string Thing(PlannedTrial t) => ShapesShown(t) ? "object" : "mug";
        string Describe(StudyMug m, PlannedTrial t) => ShapesShown(t)
            ? (m ? m_Cfg.PracticeShapeFor(m.Owner).shapeName : "other object")
            : m ? m.DisplayName : "other mug";

        static string TitleFor(PlannedTrial t) => t.training ? "Practice" : "Study";

        void Snapshot(TrialRecord r)
        {
            var table = m_Layout.Table.TablePose;
            r.tableOrigin = table.position;
            r.tableYaw_deg = table.rotation.eulerAngles.y;
            r.handRest = m_Layout.HandRest.transform.position;
            if (m_Layout.Pad) r.padCentre = m_Layout.Pad.transform.position;
            var slots = m_Layout.SlotPositions();
            if (slots.Count == 3) { r.mugSlot0 = slots[0]; r.mugSlot1 = slots[1]; r.mugSlot2 = slots[2]; }
        }

        // ---------------------------------------------------------------- frame loop

        void Update()
        {
            if (!Running || m_Machine?.Current == null) return;
            double now = MonotonicClock.Now;
            var e = m_Effectors.ResponseEffector(m_Cfg.responseHand);
            float dist = float.PositiveInfinity, height = float.PositiveInfinity;
            if (e != null)
            {
                m_Layout.HandRest.Measure(e.restPoint, out dist, out height);
                m_Layout.HandRest.Sample(now, e.restPoint);
            }
            var input = new FrameInput
            {
                time = now, frame = Time.frameCount, frameDt = Time.unscaledDeltaTime,
                restDistance_m = dist, restHeight_m = height, handSpeed_mps = m_Layout.HandRest.Speed,
                handTracked = e != null, headTracked = m_Effectors.HeadTracked, restEffector = e?.id ?? ""
            };
            var planned = m_Machine.Current.planned;
            if (planned.task == StudyTask.PickPlace && m_Layout.Pad)
                input.target = m_Layout.Pad.Evaluate(m_Cfg, m_Layout.MugFor(planned.targetOwner), m_Layout.Table.TablePose);
            m_Machine.Tick(input);
            UpdatePrompt(now);
        }

        void UpdatePrompt(double now)
        {
            var t = m_Machine.Current.planned;
            string hand = m_Cfg.HandName;
            switch (m_Machine.State)
            {
                case TrialState.AwaitStart:
                    bool onRest = m_Machine.HandOnRest;
                    m_Layout.HandRest.Show(onRest ? HandRestMarker.Visual.Ready : HandRestMarker.Visual.Idle);
                    if (onRest) { m_AwaitStartSince = now; m_IdlePromptShown = false; }
                    string body = onRest ? "Hold still..." : $"Place your {hand} hand on the blue oval.";
                    if (!onRest && now - m_AwaitStartSince > m_Cfg.idlePrompt_s)
                    {
                        if (!m_IdlePromptShown) { m_IdlePromptShown = true; m_Logger.LogSessionEvent("IdlePrompt"); }
                        body = $"Place your {hand} hand flat on the blue oval in front of you to continue.";
                    }
                    m_Panel.Show(TitleFor(t), body, m_Progress);
                    break;
                case TrialState.Foreperiod:
                    m_Layout.HandRest.Show(HandRestMarker.Visual.Ready);
                    m_Panel.Show(TitleFor(t), m_Cfg.cueStyle == CueStyle.OwnerCommand
                        ? (t.training ? $"Keep your hand on the oval and wait for the instruction. Then pick up that {Thing(t)} and put it on the white square." : "Wait for the instruction.")
                        : "Wait for a mug to light up.", m_Progress);
                    break;
                case TrialState.AwaitMovement:
                case TrialState.AwaitContact:
                case TrialState.AwaitGrab:
                    m_Layout.HandRest.Show(HandRestMarker.Visual.Idle);
                    m_Panel.Show(TitleFor(t), t.training ? $"Pick up the {Thing(t)} named in the instruction and put it on the white square." : "", m_Progress);
                    break;
                case TrialState.AwaitPlacement:
                    m_Panel.Show(TitleFor(t), t.training ? "Now put it down inside the white square and let go." : "", m_Progress);
                    break;
                case TrialState.ConfirmingPlacement:
                    m_Panel.Show(TitleFor(t), "", m_Progress);
                    break;
            }
        }

        // ---------------------------------------------------------------- ITrialSink

        public void Emit(StudyEvent e)
        {
            m_Logger.LogEvent(e);
            if (e.type == "State:Foreperiod") TrialReady?.Invoke();
        }

        /// <summary>
        /// Cue onset/offset. OwnerCommand: the command ("Pick up your mug") appears above the mugs; the target also
        /// lights up only where configured (practice by default). Highlight: the target lights up.
        /// </summary>
        public void CueChanged(Owner target, bool on, double time, int frame)
        {
            if (on) CueOnset?.Invoke();
            var planned = m_Machine?.Current?.planned;
            bool practice = planned != null && planned.training;
            if (m_CueDisplay)
            {
                if (on && m_Cfg.cueStyle == CueStyle.OwnerCommand) m_CueDisplay.Show(planned != null ? m_Cfg.CueCommand(planned) : m_Cfg.CueCommand(target), m_Cfg.cueSecondLine);
                else m_CueDisplay.Hide();
            }
            var mug = m_Layout.MugFor(target);
            if (mug) mug.SetCue(on && m_Cfg.HighlightTarget(practice), m_Cfg.cueColor, m_Cfg.cueIntensity);
        }

        /// <summary>Participant wording for the cue, e.g. "the named mug" or "the mug that lights up".</summary>
        string CueWord => m_Cfg.cueStyle == CueStyle.OwnerCommand ? "the instruction" : "a mug light up";

        public void TrialFinished(TrialRecord record)
        {
            CaptureWorkbookPoses(record);
            m_BlockRecords.Add(record);
            TrialEnded?.Invoke();
            // Tracking loss is detected inside the state machine; remember it so the pause resumes automatically.
            if (record.outcome == TrialOutcome.TrackingLoss && !m_PauseReason.HasValue) m_PauseReason = FaultReason.TrackingLoss;
            // The outcome is fixed before this commit, so the flush never falls inside a timed response.
            if (!m_Logger.CommitTrial(record)) RequestPause(FaultReason.LoggingFailure, m_Logger.LastError);
            TrialCommitted?.Invoke(record);
        }

        /// <summary>
        /// Data workbook poses in table coordinates, taken as the trial ends (= placement confirmation on success, so
        /// the mug has settled): the grabbed mug once it was put down, the placement square, and the grabbing
        /// hand/controller at release. Blank when there was no release (e.g. a wrong grab ends the trial).
        /// </summary>
        void CaptureWorkbookPoses(TrialRecord r)
        {
            var table = m_Layout.Table.TablePose;
            var inv = Quaternion.Inverse(table.rotation);
            Vector3 P(Vector3 world) => inv * (world - table.position);
            Vector3 R(Quaternion world) { var e = (inv * world).eulerAngles; return new Vector3(Wrap(e.x), Wrap(e.y), Wrap(e.z)); }
            if (m_ReleasePose.HasValue)
            {
                r.hasReleasePose = true;
                r.releaseInteractorPos = P(m_ReleasePose.Value.position);
                r.releaseInteractorEuler = R(m_ReleasePose.Value.rotation);
            }
            // Only a mug that was actually put down has a placement (a wrong grab ends the trial in the hand).
            if (r.GrabbedAfterCue && r.releaseTime.HasValue && Enum.TryParse(r.contactOwner, out Owner o) && m_Layout.MugFor(o) is StudyMug mug && mug)
            {
                r.hasMugPose = true;
                r.mugPos = P(mug.transform.position);
                r.mugEuler = R(mug.transform.rotation);
            }
            if (m_Layout.Pad)
            {
                r.hasPadPose = true;
                r.padPos = P(m_Layout.Pad.transform.position);
                r.padEuler = R(m_Layout.Pad.transform.rotation);
            }
        }

        static float Wrap(float deg) { deg %= 360f; if (deg > 180f) deg -= 360f; if (deg <= -180f) deg += 360f; return deg; }

        void SetAllCues(bool on)
        {
            if (!m_Layout) return;
            foreach (var m in m_Layout.Mugs) if (m) m.SetCue(on, m_Cfg ? m_Cfg.cueColor : Color.yellow, m_Cfg ? m_Cfg.cueIntensity : 1f);
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus && !IgnoreFocus && Running) RequestPause(FaultReason.FocusLoss, "application focus lost");
        }

        void OnApplicationPause(bool paused)
        {
            if (paused && !IgnoreFocus && Running) RequestPause(FaultReason.FocusLoss, "application paused");
        }
    }
}
