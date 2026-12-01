using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace XRStudy.Task1
{
    /// <summary>SplitMix64: fully specified PRNG so a saved seed reproduces the schedule on any runtime.</summary>
    public sealed class StudyRng
    {
        ulong m_State;
        public StudyRng(long seed) { m_State = unchecked((ulong)seed); }

        public ulong NextULong()
        {
            unchecked
            {
                ulong z = m_State += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        public int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            return (int)(NextDouble() * maxExclusive);
        }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = NextInt(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        public static long NewSeed()
        {
            var bytes = Guid.NewGuid().ToByteArray();
            long s = BitConverter.ToInt64(bytes, 0) & long.MaxValue;
            return s == 0 ? 1 : s;
        }
    }

    [Serializable]
    public class PlannedTrial
    {
        public string plannedTrialId;
        public int blockIndex;          // 0 = training, 1..n = experimental blocks
        public string blockId;          // "Training", "B1", "B2"
        public int trialIndexInBlock;   // 0-based position in the block's planned order
        public bool training;
        public StudyTask task;
        public PresenceCondition presence;
        public string layoutName;
        public int mugOrderIndex;
        public Owner targetOwner;
        public int targetSlot;
        public string targetSlotName;
    }

    [Serializable]
    public class ScheduledBlock
    {
        public string blockId;
        public int blockIndex;
        public bool training;
        public PresenceCondition presence;
        public string layoutName;
        public List<PlannedTrial> trials = new List<PlannedTrial>();
    }

    [Serializable]
    public class StudySchedule
    {
        public string scheduleId;
        public string participantId;
        public StudyTask task = StudyTask.PickPlace;
        public long seed;
        public string generatorVersion = ScheduleGenerator.Version;
        public string conditionOrder;        // "AbsentFirst" | "PresentFirst"
        public string conditionOrderSource;  // "Auto(participant id)" | "Manual"
        public int mugOrderIndex;
        public string mugOrderLabel;         // e.g. "P1-N-NPC" (left to right)
        public string mugOrderSource;
        public int trialsPerBlock;
        public ScheduledBlock training;                                     // first practice block
        public List<ScheduledBlock> blocks = new List<ScheduledBlock>();      // experimental blocks in run order
        /// <summary>Everything in run order: each task's practice block followed by its experimental blocks.</summary>
        public List<ScheduledBlock> sequence = new List<ScheduledBlock>();
        public string conditionSelection = "Both";
        public int counterbalanceRow;                                        // 1..12 (participant number cycles through the table)

        public string ToCsv()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Csv.Row("schedule_id", "participant_id", "task", "rng_seed", "condition_order", "mug_order", "block", "is_training",
                "agent_present", "layout_name", "trial_index", "planned_trial_id", "target_ownership", "target_slot"));
            void Add(ScheduledBlock b)
            {
                foreach (var t in b.trials)
                    sb.AppendLine(Csv.Row(scheduleId, participantId, t.task.ToString(), seed.ToString(CultureInfo.InvariantCulture), conditionOrder, mugOrderLabel,
                        t.blockId, Csv.B(t.training), Csv.B(t.presence == PresenceCondition.AgentPresent), t.layoutName,
                        Csv.I(t.trialIndexInBlock + 1), t.plannedTrialId, t.targetOwner.ToString(), t.targetSlotName));
            }
            if (sequence.Count > 0) foreach (var b in sequence) Add(b);
            else
            {
                if (training != null) Add(training);
                foreach (var b in blocks) Add(b);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Within-subject schedule: a training block, then one block per agent condition. Inside every block the
    /// target ownership (Owned / Neutral / AgentOwned) appears equally often in a seeded random order with a
    /// bounded run length. Condition order and mug order are counterbalanced from the participant ID by default.
    /// </summary>
    public static class ScheduleGenerator
    {
        public const string Version = "3.0.0";

        /// <summary>Stable number from a participant ID: its digits if it has any, else an FNV-1a hash.</summary>
        public static long ParticipantNumber(string participantId)
        {
            var digits = new StringBuilder();
            foreach (var c in participantId ?? "") if (char.IsDigit(c)) digits.Append(c);
            if (digits.Length > 0 && digits.Length <= 15) return long.Parse(digits.ToString(), CultureInfo.InvariantCulture);
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (var c in participantId ?? "") { h ^= c; h *= 1099511628211UL; }
                return (long)(h & 0x7FFFFFFFFFFFFFFFUL);
            }
        }

        /// <summary>Rows in the between-participant counterbalancing table: 2 Alex orders x 6 left-to-right mug orders.</summary>
        public const int CounterbalanceRows = 12;

        /// <summary>
        /// 0-based counterbalancing row: P1 -> row 0, P2 -> row 1, ... P12 -> row 11, P13 -> row 0 again.
        /// Participant numbers are 1-based, so P1 is the first row (P0 is treated like P12).
        /// </summary>
        public static int CounterbalanceRow(string participantId)
        {
            long n = ParticipantNumber(participantId);
            return (int)(((n - 1) % CounterbalanceRows + CounterbalanceRows) % CounterbalanceRows);
        }

        /// <summary>Alex order alternates every participant (P1 without Alex first, P2 with Alex first, ...).</summary>
        public static PresenceCondition AutoFirstCondition(string participantId) =>
            CounterbalanceRow(participantId) % 2 == 0 ? PresenceCondition.AgentAbsent : PresenceCondition.AgentPresent;

        /// <summary>
        /// Left-to-right mug order changes every 2 participants (one with each Alex order), so every 12 consecutive
        /// participants cross all six mug orders with both Alex orders exactly once.
        /// </summary>
        public static int AutoMugOrder(string participantId) => (CounterbalanceRow(participantId) / 2) % 6;

        /// <summary>Both agent conditions (kept for existing callers and tests; the task is always pick & place).</summary>
        public static StudySchedule Generate(ProtocolConfig cfg, long seed, string sessionId, string participantId,
            ConditionOrderMode orderMode, MugOrderMode mugOrderMode, int trialsPerBlock) =>
            Generate(cfg, seed, sessionId, participantId, orderMode, mugOrderMode, trialsPerBlock, ConditionSelection.Both);

        /// <summary>
        /// Session plan: a pick & place practice block, then one block per selected agent condition (order
        /// counterbalanced when both). Ownership is balanced within every block.
        /// </summary>
        public static StudySchedule Generate(ProtocolConfig cfg, long seed, string sessionId, string participantId,
            ConditionOrderMode orderMode, MugOrderMode mugOrderMode, int trialsPerBlock, ConditionSelection conditions) =>
            GenerateCore(cfg, seed, sessionId, participantId, orderMode, mugOrderMode, trialsPerBlock, conditions);

        static StudySchedule GenerateCore(ProtocolConfig cfg, long seed, string sessionId, string participantId,
            ConditionOrderMode orderMode, MugOrderMode mugOrderMode, int trialsPerBlock, ConditionSelection conditions)
        {
            const StudyTask task = StudyTask.PickPlace;
            if (seed == 0) throw new ArgumentException("Seed must be non-zero.");
            var rng = new StudyRng(seed);

            PresenceCondition first = conditions == ConditionSelection.AgentAbsentOnly ? PresenceCondition.AgentAbsent
                : conditions == ConditionSelection.AgentPresentOnly ? PresenceCondition.AgentPresent
                : orderMode switch
                {
                    ConditionOrderMode.AbsentFirst => PresenceCondition.AgentAbsent,
                    ConditionOrderMode.PresentFirst => PresenceCondition.AgentPresent,
                    _ => AutoFirstCondition(participantId)
                };
            var second = first == PresenceCondition.AgentAbsent ? PresenceCondition.AgentPresent : PresenceCondition.AgentAbsent;
            int mugOrder = mugOrderMode == MugOrderMode.Fixed ? 0 : AutoMugOrder(participantId);
            int perBlock = cfg.BalancedTrialsPerBlock(trialsPerBlock);

            var firstLayout = LayoutFor(cfg, first);
            var s = new StudySchedule
            {
                scheduleId = sessionId + "_sched",
                participantId = participantId,
                task = task,
                seed = seed,
                conditionOrder = first == PresenceCondition.AgentAbsent ? "AbsentFirst" : "PresentFirst",
                conditionOrderSource = conditions != ConditionSelection.Both ? "Single condition" : orderMode == ConditionOrderMode.Auto ? "Auto(participant id)" : "Manual",
                mugOrderIndex = firstLayout ? firstLayout.EffectiveOrder(mugOrder) : 0,
                mugOrderSource = mugOrderMode == MugOrderMode.Auto ? "Auto(participant id)" : "Fixed",
                trialsPerBlock = perBlock,
                counterbalanceRow = CounterbalanceRow(participantId) + 1,
            };
            s.mugOrderLabel = firstLayout ? firstLayout.OrderLabel(mugOrder, o => cfg.Visual(o).label) : "";

            if (conditions != ConditionSelection.Both) s.conditionOrder = first == PresenceCondition.AgentAbsent ? "AbsentOnly" : "PresentOnly";
            var presences = conditions == ConditionSelection.Both ? new[] { first, second } : new[] { first };

            s.conditionSelection = conditions.ToString();

            // Practice (cube, ball, cylinder) always runs without the agent: the agent is first seen in the ownership
            // introduction. Its trials are logged with agentPresent = 0.
            var tr = MakeBlock(cfg, rng, "Training", 0, true, PresenceCondition.AgentAbsent, cfg.trainingTrials, mugOrder, task);
            s.sequence.Add(tr);
            s.training = tr;
            for (int c = 0; c < presences.Length; c++)
            {
                var b = MakeBlock(cfg, rng, "B" + (c + 1), c + 1, false, presences[c], perBlock, mugOrder, task);
                s.sequence.Add(b);
                s.blocks.Add(b);
            }
            return s;
        }

        /// <summary>
        /// After the participant's mug choice: points every experimental trial's target slot at the slot where the mug
        /// with that role actually stands. Only the slot fields change; the target role sequence (the trial order drawn
        /// from the seed) is untouched. Practice trials keep their provisional slots (practice happens before the choice).
        /// </summary>
        public static void ResolveTargetSlots(StudySchedule s, Func<Owner, int> slotOfRole, Func<int, string> slotName)
        {
            foreach (var b in s.blocks)
                foreach (var t in b.trials)
                {
                    t.targetSlot = slotOfRole(t.targetOwner);
                    t.targetSlotName = slotName(t.targetSlot);
                }
        }

        public static StudyLayout LayoutFor(ProtocolConfig cfg, PresenceCondition p) =>
            p == PresenceCondition.AgentPresent ? cfg.agentPresentLayout : cfg.agentAbsentLayout;

        static ScheduledBlock MakeBlock(ProtocolConfig cfg, StudyRng rng, string id, int index, bool training,
            PresenceCondition presence, int count, int mugOrder, StudyTask task)
        {
            var layout = LayoutFor(cfg, presence);
            var block = new ScheduledBlock { blockId = id, blockIndex = index, training = training, presence = presence, layoutName = layout ? layout.layoutName : "" };
            var targets = BalancedSequence(rng, count, Math.Max(1, cfg.maxSameTargetRun));
            for (int i = 0; i < targets.Count; i++)
            {
                int slot = layout ? layout.SlotOf(targets[i], mugOrder) : (int)targets[i];
                block.trials.Add(new PlannedTrial
                {
                    plannedTrialId = $"{id}-T{i + 1:00}",
                    blockIndex = index,
                    blockId = id,
                    trialIndexInBlock = i,
                    training = training,
                    task = task,
                    presence = presence,
                    layoutName = block.layoutName,
                    mugOrderIndex = layout ? layout.EffectiveOrder(mugOrder) : 0,
                    targetOwner = targets[i],
                    targetSlot = slot,
                    targetSlotName = layout ? layout.slots[slot].slotName : slot.ToString(),
                });
            }
            return block;
        }

        /// <summary>Equal counts per ownership (count rounded up to a multiple of 3), shuffled, run length bounded.</summary>
        public static List<Owner> BalancedSequence(StudyRng rng, int count, int maxRun)
        {
            int n = Math.Max(1, (count + 2) / 3);
            var list = new List<Owner>();
            for (int i = 0; i < n; i++) { list.Add(Owner.Owned); list.Add(Owner.Neutral); list.Add(Owner.AgentOwned); }
            for (int attempt = 0; attempt < 500; attempt++)
            {
                rng.Shuffle(list);
                if (LongestRun(list) <= maxRun) break;
            }
            return list;
        }

        public static int LongestRun(List<Owner> list)
        {
            int best = 0, run = 0;
            for (int i = 0; i < list.Count; i++)
            {
                run = i > 0 && list[i] == list[i - 1] ? run + 1 : 1;
                if (run > best) best = run;
            }
            return best;
        }
    }
}
