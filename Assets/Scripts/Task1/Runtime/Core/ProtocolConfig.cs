using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace XRStudy.Task1
{
    public enum PracticeShapeKind { Cube, Sphere, Cylinder }

    /// <summary>
    /// A plain shape shown in place of one mug during pick & place practice. It sits in that mug's slot (so it
    /// follows the counterbalanced mug order) and uses the mug's grab collider, contact volume and physics.
    /// </summary>
    [Serializable]
    public class PracticeShape
    {
        [Tooltip("The mug whose slot this shape takes during practice.")]
        public Owner slotOwner;
        [Tooltip("Name used in the practice cue, e.g. \"cube\" -> \"Pick up the cube\".")]
        public string shapeName = "cube";
        public PracticeShapeKind kind;
        public Color color = Color.yellow;
        [Tooltip("Normalized prefab (made by XR Study > Task 1 > Set Up Mug Models).")]
        public GameObject model;
    }

    /// <summary>Visual identity of one ownership category (labels/colours/shapes from the study slides).</summary>
    [Serializable]
    public class OwnershipVisual
    {
        public Owner owner;
        public string label = "P1";
        public string colorName = "blue";
        public Color color = Color.blue;
        public MugShape shape = MugShape.Diamond;
        [Tooltip("Optional mug model (normalized prefab). Replaces the plain mug's look; contact volume, colliders and physics stay identical.")]
        public GameObject model;
        [Tooltip("How the mug is named to participants, e.g. \"blue mug with the birds\". Empty = colour + shape.")]
        public string displayName = "";
        [Tooltip("Show the label/shape sticker on the mug (always shown on plain mugs).")]
        public bool showSticker = false;

        /// <summary>Participant-facing description, e.g. "blue mug with the birds" or "blue mug with the diamond".</summary>
        public string Describe() => !string.IsNullOrEmpty(displayName) ? displayName : $"{colorName} mug with the {shape.ToString().ToLowerInvariant()}";
    }

    /// <summary>
    /// Versioned protocol parameters (timing, tolerances, counts, visuals). Layout geometry lives in
    /// <see cref="StudyLayout"/> assets. A frozen copy + SHA-256 hash is saved with every session.
    /// </summary>
    [CreateAssetMenu(menuName = "XR Study/Task 1 Protocol Config", fileName = "Task1ProtocolConfig")]
    public class ProtocolConfig : ScriptableObject
    {
        [Header("Identity")]
        public string protocolId = "Task1-MugPickPlace-MR";
        public string protocolVersion = "0.2.0-pilot";
        public string schemaVersion = "2.0";
        public string taskId = "Task1";

        [Header("Layouts (one per agent condition; Layout 2 = Layout 1 + agent)")]
        public StudyLayout agentAbsentLayout;
        public StudyLayout agentPresentLayout;

        [Header("Response hand and hand rest")]
        [Tooltip("Hand that rests on the marker and is expected to respond. Contacts by either hand are logged.")]
        public StudyHand responseHand = StudyHand.Right;
        [Tooltip("Horizontal tolerance around the hand-rest marker centre.")]
        public float restRadius_m = 0.07f;
        [Tooltip("Max height of the resting hand point above the table.")]
        public float restMaxHeight_m = 0.12f;
        [Tooltip("Continuous time on the marker before a trial can start (debounce + readiness).")]
        public float restHold_s = 0.5f;
        public float stillnessSpeed_mps = 0.15f;
        public float speedWindow_s = 0.1f;

        [Header("Foreperiod and cue")]
        public float foreperiodMin_s = 0.8f;
        public float foreperiodMax_s = 1.5f;
        [Tooltip("OwnerCommand: \"Pick up your mug\" / \"Pick up Alex's mug\" / \"Pick up no one's mug\". Highlight: the target mug lights up.")]
        public CueStyle cueStyle = CueStyle.OwnerCommand;
        [Tooltip("With OwnerCommand: also light up the target during practice trials.")]
        public bool highlightTargetInPractice = false;
        [Tooltip("With OwnerCommand: also light up the target during experimental blocks.")]
        public bool highlightTargetInStudy = false;
        [Tooltip("Cue command; {mug} is replaced by the owner phrase below.")]
        public string pickPlaceCommand = "Pick up {mug}";
        [Tooltip("Smaller second line under every cue (practice and study). Empty = none.")]
        public string cueSecondLine = "and put it on the white square";
        [Tooltip("Label printed on the placement square. Empty = none.")]
        public string padLabel = "PLACE HERE";
        public string ownedPhrase = "your mug";
        [Tooltip("{agent} is replaced by the agent name.")]
        public string agentOwnedPhrase = "{agent}'s mug";
        public string neutralPhrase = "no one's mug";
        [Tooltip("0 = cue stays on until the response (touch) / grab (pick & place).")]
        public float cueDuration_s = 0f;
        public Color cueColor = new Color(1f, 0.85f, 0.15f, 1f);
        public float cueIntensity = 2.5f;

        [Header("Movement onset (leaving the rest marker)")]
        public float onsetMarginBeyondRest_m = 0.02f;
        public float onsetPersistence_s = 0.05f;

        [Header("Contact")]
        [Tooltip("Contact volume = mug radius + this padding (also above the rim).")]
        public float contactPadding_m = 0.01f;
        public float hoverDistance_m = 0.05f;
        [Tooltip("An effector must move this far out before the same mug can register a new contact.")]
        public float contactRearm_m = 0.02f;
        [Tooltip("Soft glow when a hand comes near a mug (introduction and ownership quiz pages).")]
        public bool hoverHighlight = true;
        [Tooltip("Also show the hover glow during practice trials.")]
        public bool hoverHighlightInPractice = false;
        [Tooltip("Also show the hover glow during experimental blocks. Off: mugs never change look during the study except for the cue.")]
        public bool hoverHighlightInStudyBlocks = false;

        [Header("Practice objects (pick & place practice uses plain shapes instead of the mugs)")]
        public bool practiceWithShapes = true;
        [Tooltip("Practice cue; {shape} is replaced by the shape name, e.g. \"Pick up the cube\".")]
        public string practiceCommand = "Pick up the {shape}";
        public List<PracticeShape> practiceShapes = new List<PracticeShape>
        {
            new PracticeShape { slotOwner = Owner.Owned, shapeName = "cube", kind = PracticeShapeKind.Cube, color = new Color(0.98f, 0.82f, 0.22f) },
            new PracticeShape { slotOwner = Owner.Neutral, shapeName = "ball", kind = PracticeShapeKind.Sphere, color = new Color(0.66f, 0.45f, 0.88f) },
            new PracticeShape { slotOwner = Owner.AgentOwned, shapeName = "cylinder", kind = PracticeShapeKind.Cylinder, color = new Color(0.98f, 0.56f, 0.20f) },
        };

        [Header("Task")]
        [Tooltip("Agent conditions preselected on the setup screen.")]
        public ConditionSelection defaultConditions = ConditionSelection.Both;

        [Header("Pick & place (spec section 9 pilot values; pad size lives in the StudyLayout)")]
        [Tooltip("Max time from grabbing the mug to placing it (s). 0 = no time limit (default).")]
        public float grabToPlacementTimeout_s = 0f;
        [Tooltip("Max time after an in-pad release for the stability check to succeed.")]
        public float placementSettleTimeout_s = 3f;
        public float padVerticalTolerance_m = 0.02f;
        public float padMaxTilt_deg = 15f;
        public float placementMaxSpeed_mps = 0.03f;
        public float placementMaxAngularSpeed_degps = 10f;
        public float placementHold_s = 0.3f;
        public float dropBelowTable_m = 0.08f;
        public float outOfBoundsRadius_m = 1.0f;

        [Header("Timeouts and pacing")]
        [Tooltip("Max time from the cue to moving / grabbing (s). 0 = no time limit (default): the trial waits for the participant.")]
        public float cueToContactTimeout_s = 0f;
        public float trackingLossGrace_s = 0.15f;
        public float interTrialInterval_s = 1.0f;
        public float trainingFeedback_s = 1.6f;
        public float neutralFeedback_s = 0.5f;
        [Tooltip("Re-show the instruction if the participant has not rested the hand for this long.")]
        public float idlePrompt_s = 6f;
        public float slowFrameFactor = 1.5f;

        [Header("Design")]
        [Tooltip("Default experimental trials per block (rounded up to a multiple of 3 for balance).")]
        public int trialsPerBlock = 12;
        public int trainingTrials = 6;
        [Tooltip("Longest run of the same target ownership in a row.")]
        public int maxSameTargetRun = 2;
        [Tooltip("0 = generate and save a new seed per session.")]
        public long seed = 0;
        public ConditionOrderMode conditionOrder = ConditionOrderMode.Auto;
        public MugOrderMode mugOrder = MugOrderMode.Auto;


        [Header("Mug identity (default: slide colours/shapes)")]
        public List<OwnershipVisual> ownershipVisuals = new List<OwnershipVisual>
        {
            new OwnershipVisual { owner = Owner.Owned, label = "P1", colorName = "blue", color = new Color(0.36f, 0.62f, 1f), shape = MugShape.Diamond, displayName = "blue mug with the birds" },
            new OwnershipVisual { owner = Owner.Neutral, label = "N", colorName = "green", color = new Color(0.42f, 0.80f, 0.45f), shape = MugShape.Triangle, displayName = "flowered mug" },
            new OwnershipVisual { owner = Owner.AgentOwned, label = "NPC", colorName = "red", color = new Color(0.93f, 0.40f, 0.40f), shape = MugShape.Square, displayName = "striped red and blue mug" },
        };
        public string agentName = "Alex";
        [Tooltip("Agent body for Layout 2 (same for every participant unless changed here).")]
        public AgentAvatar agentAvatar = AgentAvatar.VirtualHumanMale;

        [Header("Display")]
        public float targetRefreshRate_hz = 90f;

        [Header("Real table (for the invisible occluder that hides the agent's legs behind the table)")]
        public float realTableWidth_m = 1.2f;
        public float realTableDepth_m = 0.8f;

        [Header("Calibration")]
        [Tooltip("Fingertip calibration: height of the tracked index-tip joint above the table when the fingertip pad touches it.")]
        public float fingertipOnTableHeight_m = 0.008f;
        [Tooltip("Fingertip calibration: the finger must stay within this radius for Capture Hold seconds.")]
        public float calibrationStillRadius_m = 0.004f;
        public float calibrationCaptureHold_s = 1.0f;
        [Tooltip("Fingertip calibration: the two edge touches must be at least this far apart.")]
        public float calibrationMinSpan_m = 0.25f;
        [Tooltip("Fingertip calibration: the two edge touches may differ in height by at most this much.")]
        public float calibrationMaxHeightDiff_m = 0.015f;
        [Tooltip("Plausibility of a table-height touch: the table top must be this far below the eyes (seated) - a finger held in the air is not accepted.")]
        public float tableMinBelowEyes_m = 0.15f;
        public float tableMaxBelowEyes_m = 0.90f;
        [Tooltip("A table-height touch must be within this horizontal distance of a mug, the square or the oval.")]
        public float heightTouchMaxDistanceFromMugs_m = 0.30f;
        [Tooltip("Controller-flat calibration: height of the controller's GRIP pose (handle centre) above the table when it lies flat, buttons up. Only a starting value - the fingertip touch on the check page sets the exact height.")]
        public float controllerOnTableHeight_m = 0.025f;

        /// <summary>Owner phrase, e.g. "your mug", "Alex's mug", "no one's mug".</summary>
        public string OwnerPhrase(Owner o) =>
            (o == Owner.Owned ? ownedPhrase : o == Owner.AgentOwned ? agentOwnedPhrase : neutralPhrase).Replace("{agent}", agentName);

        /// <summary>The cue command for a study trial, e.g. "Pick up Alex's mug".</summary>
        public string CueCommand(Owner target, StudyTask task = StudyTask.PickPlace) => Capitalise(pickPlaceCommand.Replace("{mug}", OwnerPhrase(target)));

        /// <summary>The cue for a planned trial: practice trials name the shape ("Pick up the cube") when practice uses shapes.</summary>
        public string CueCommand(PlannedTrial t) =>
            t != null && t.training && practiceWithShapes ? Capitalise(practiceCommand.Replace("{shape}", PracticeShapeFor(t.targetOwner).shapeName))
            : CueCommand(t != null ? t.targetOwner : Owner.Owned);

        /// <summary>The practice shape that stands in for the mug of this owner (same slot, same counterbalanced position).</summary>
        public PracticeShape PracticeShapeFor(Owner o) =>
            practiceShapes.Find(s => s.slotOwner == o) ?? new PracticeShape { slotOwner = o, shapeName = o.ToString().ToLowerInvariant() };

        static string Capitalise(string text) => text.Length > 0 ? char.ToUpperInvariant(text[0]) + text.Substring(1) : text;

        /// <summary>Whether the target mug lights up at the cue in this kind of block.</summary>
        public bool HighlightTarget(bool practice) =>
            cueStyle == CueStyle.Highlight || (practice ? highlightTargetInPractice : highlightTargetInStudy);

        public string HandName => responseHand == StudyHand.Right ? "right" : "left";

        public OwnershipVisual Visual(Owner o) => ownershipVisuals.Find(v => v.owner == o) ?? new OwnershipVisual { owner = o, label = o.ToString() };

        public int BalancedTrialsPerBlock(int requested) => Math.Max(3, ((requested + 2) / 3) * 3);

        public ProtocolConfig CreateFrozenCopy()
        {
            var copy = CreateInstance<ProtocolConfig>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(this), copy);
            copy.name = name + " (session copy)";
            copy.hideFlags = HideFlags.DontSave;
            return copy;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        public string ComputeHash()
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(JsonUtility.ToJson(this)));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public List<string> Validate()
        {
            var p = new List<string>();
            if (!agentAbsentLayout || !agentPresentLayout) p.Add("Both layouts must be assigned.");
            else
            {
                p.AddRange(agentAbsentLayout.Validate());
                p.AddRange(agentPresentLayout.Validate());
            }
            if (foreperiodMax_s < foreperiodMin_s) p.Add("Foreperiod max is below min.");
            if (restRadius_m <= 0f) p.Add("Rest radius must be positive.");
            if (trainingTrials < 3) p.Add("Use at least 3 training trials.");
            foreach (Owner o in Enum.GetValues(typeof(Owner)))
                if (ownershipVisuals.Find(v => v.owner == o) == null) p.Add("Missing visual for " + o);
            return p;
        }
    }
}
