using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRStudy.Task1.Tests
{
    public class ScheduleAndLayoutTests
    {
        ProtocolConfig m_Cfg;
        [SetUp] public void SetUp() => m_Cfg = TestFixtures.Config();
        [TearDown] public void TearDown() => TestFixtures.Destroy(m_Cfg);

        StudySchedule Gen(string pid = "P7", long seed = 123, int perBlock = 12,
            ConditionOrderMode order = ConditionOrderMode.Auto, MugOrderMode mugs = MugOrderMode.Auto) =>
            ScheduleGenerator.Generate(m_Cfg, seed, "S", pid, order, mugs, perBlock);

        [Test]
        public void EveryBlockBalancesOwnership()
        {
            var s = Gen(perBlock: 12);
            Assert.AreEqual(2, s.blocks.Count);
            Assert.AreNotEqual(s.blocks[0].presence, s.blocks[1].presence, "one block per agent condition");
            foreach (var b in s.blocks.Concat(new[] { s.training }))
                foreach (Owner o in System.Enum.GetValues(typeof(Owner)))
                    Assert.AreEqual(b.trials.Count / 3, b.trials.Count(t => t.targetOwner == o), $"{b.blockId} {o}");
            Assert.IsTrue(s.training.trials.All(t => t.training));
            Assert.IsFalse(s.blocks.SelectMany(b => b.trials).Any(t => t.training));
        }

        [Test]
        public void TrialCountRoundsUpToMultipleOfThree()
        {
            Assert.AreEqual(12, Gen(perBlock: 11).blocks[0].trials.Count);
            Assert.AreEqual(3, Gen(perBlock: 1).blocks[1].trials.Count);
        }

        [Test]
        public void RunLengthIsBounded()
        {
            for (long seed = 1; seed < 40; seed++)
                foreach (var b in Gen(seed: seed, perBlock: 30).blocks)
                    Assert.LessOrEqual(ScheduleGenerator.LongestRun(b.trials.Select(t => t.targetOwner).ToList()), m_Cfg.maxSameTargetRun);
        }

        [Test]
        public void SameSeedReproducesSchedule()
        {
            Assert.AreEqual(Gen(seed: 99).ToCsv(), Gen(seed: 99).ToCsv());
            Assert.AreNotEqual(Gen(seed: 99).ToCsv(), Gen(seed: 100).ToCsv());
        }

        [Test]
        public void ConditionOrderCounterbalancesByParticipantId()
        {
            Assert.AreEqual("AbsentFirst", Gen("P1").conditionOrder);
            Assert.AreEqual("PresentFirst", Gen("P2").conditionOrder);
            Assert.AreEqual("AbsentFirst", Gen("P3").conditionOrder);
            Assert.AreEqual("PresentFirst", Gen("P1", order: ConditionOrderMode.PresentFirst).conditionOrder);
            Assert.AreEqual(PresenceCondition.AgentAbsent, Gen("P1").training.presence, "practice is always without the agent");
            Assert.AreEqual(PresenceCondition.AgentPresent, Gen("P2").blocks[0].presence, "P2 starts with the agent");
            Assert.AreEqual(PresenceCondition.AgentAbsent, Gen("P2").training.presence, "practice is without the agent even then");
            Assert.IsTrue(Gen("P2").training.trials.TrueForAll(t => t.presence == PresenceCondition.AgentAbsent && t.training));
        }

        [Test]
        public void MugOrderCyclesThroughAllSixOrders()
        {
            var labels = Enumerable.Range(1, 12).Select(i => Gen("P" + i).mugOrderLabel).Distinct().ToList();
            Assert.AreEqual(6, labels.Count);
            Assert.AreEqual("P1-N-NPC", Gen("P5", mugs: MugOrderMode.Fixed).mugOrderLabel);
        }

        [Test]
        public void TargetSlotMatchesLayoutAndOrder()
        {
            var s = Gen("P9");
            foreach (var t in s.blocks.SelectMany(b => b.trials))
            {
                var layout = ScheduleGenerator.LayoutFor(m_Cfg, t.presence);
                Assert.AreEqual(t.targetOwner, layout.OwnerAtSlot(t.targetSlot, s.mugOrderIndex));
                Assert.AreEqual(layout.slots[t.targetSlot].slotName, t.targetSlotName);
            }
        }

        [Test] // Layout 2 = Layout 1 + agent; nothing else differs
        public void Layout2DiffersOnlyByAgent()
        {
            Assert.IsTrue(m_Cfg.agentAbsentLayout.SameMugGeometry(m_Cfg.agentPresentLayout));
            Assert.IsFalse(m_Cfg.agentAbsentLayout.showAgent);
            Assert.IsTrue(m_Cfg.agentPresentLayout.showAgent);
        }

        [Test] // Mugs in one straight line parallel to the edge, canonical order P1, N, NPC left to right
        public void Layout1IsStraightLineInCanonicalOrder()
        {
            var l = m_Cfg.agentAbsentLayout;
            var table = new Pose(new Vector3(1f, 0.74f, 2f), Quaternion.Euler(0f, 30f, 0f));
            var p = Enumerable.Range(0, 3).Select(i => l.SlotPose(table, i).position).ToArray();
            Vector3 edge = table.rotation * Vector3.right;
            Vector3 across = table.rotation * Vector3.forward;
            Assert.AreEqual(Vector3.Dot(p[0] - table.position, across), Vector3.Dot(p[2] - table.position, across), 1e-5f, "same depth");
            Assert.Less(Vector3.Dot(p[0], edge), Vector3.Dot(p[1], edge));
            Assert.Less(Vector3.Dot(p[1], edge), Vector3.Dot(p[2], edge));
            Assert.AreEqual(0.74f, p[1].y, 1e-5f, "on the table surface");
            Assert.AreEqual(new[] { Owner.Owned, Owner.Neutral, Owner.AgentOwned }, Enumerable.Range(0, 3).Select(i => l.OwnerAtSlot(i, 0)).ToArray());
        }

        [Test] // Future layout: a new asset, order fixed because ownership is tied to depth zones
        public void FutureLayoutNeedsNoCodeChanges()
        {
            var f = TestFixtures.Future();
            try
            {
                Assert.IsEmpty(f.Validate());
                m_Cfg.agentPresentLayout = f;
                var s = Gen("P3");
                foreach (var t in s.blocks.First(b => b.presence == PresenceCondition.AgentPresent).trials)
                    Assert.AreEqual(t.targetOwner == Owner.Owned ? "NearLeft" : t.targetOwner == Owner.Neutral ? "MiddleCenter" : "FarRight", t.targetSlotName);
            }
            finally { Object.DestroyImmediate(f); }
        }

        [Test]
        public void RngIsStableAcrossRuntimes()
        {
            var r = new StudyRng(1);
            Assert.AreEqual(0x910A2DEC89025CC1UL, r.NextULong());
            Assert.AreEqual(0xBEEB8DA1658EEC67UL, r.NextULong());
        }

        [Test]
        public void ProtocolValidates() => Assert.IsEmpty(m_Cfg.Validate());

        [Test] // Cue = owner command; no mug lights up in practice or study by default
        public void OwnerCommandCue()
        {
            Assert.AreEqual("Pick up your mug", m_Cfg.CueCommand(Owner.Owned));
            Assert.AreEqual("Pick up Alex's mug", m_Cfg.CueCommand(Owner.AgentOwned));
            Assert.AreEqual("Pick up no one's mug", m_Cfg.CueCommand(Owner.Neutral));
            Assert.AreEqual(CueStyle.OwnerCommand, m_Cfg.cueStyle);
            Assert.IsFalse(m_Cfg.HighlightTarget(true));
            Assert.IsFalse(m_Cfg.HighlightTarget(false));
            m_Cfg.cueStyle = CueStyle.Highlight;
            Assert.IsTrue(m_Cfg.HighlightTarget(false));
        }

        [Test] // Practice uses plain shapes named in the cue; study trials name the owner
        public void PracticeUsesShapes()
        {
            var s = Gen("P1");
            Assert.IsTrue(m_Cfg.practiceWithShapes);
            Assert.AreEqual(3, m_Cfg.practiceShapes.Select(x => x.shapeName).Distinct().Count());
            foreach (var t in s.training.trials)
                StringAssert.StartsWith("Pick up the ", m_Cfg.CueCommand(t));
            Assert.AreEqual("Pick up the cube", m_Cfg.CueCommand(s.training.trials.First(t => t.targetOwner == Owner.Owned)));
            foreach (var t in s.blocks.SelectMany(b => b.trials))
                Assert.AreEqual(m_Cfg.CueCommand(t.targetOwner), m_Cfg.CueCommand(t));
        }

        StudySchedule Plan(ConditionSelection c, string pid = "P7") =>
            ScheduleGenerator.Generate(m_Cfg, 77, "S", pid, ConditionOrderMode.Auto, MugOrderMode.Auto, 12, c);

        [Test] // Pick & place only: practice, then one block per agent condition
        public void PickPlaceOnlyBothConditions()
        {
            var s = Plan(ConditionSelection.Both);
            Assert.AreEqual(3, s.sequence.Count);
            Assert.AreEqual(2, s.blocks.Count);
            Assert.IsTrue(s.sequence[0].training);
            Assert.IsTrue(s.sequence.SelectMany(b => b.trials).All(t => t.task == StudyTask.PickPlace), "no touch trials");
            Assert.AreNotEqual(s.blocks[0].presence, s.blocks[1].presence, "with and without Alex");
            Assert.AreEqual(new[] { "Training", "B1", "B2" }, s.sequence.Select(b => b.blockId).ToArray());
        }

        [Test] // Without Alex only: no agent-present block anywhere
        public void WithoutAlexOnly()
        {
            var s = Plan(ConditionSelection.AgentAbsentOnly);
            Assert.AreEqual(1, s.blocks.Count);
            Assert.IsTrue(s.sequence.All(b => b.presence == PresenceCondition.AgentAbsent));
            Assert.AreEqual("AbsentOnly", s.conditionOrder);
            Assert.AreEqual(m_Cfg.agentAbsentLayout.layoutName, s.blocks[0].layoutName);
        }

        [Test]
        public void WithAlexOnly()
        {
            var s = Plan(ConditionSelection.AgentPresentOnly, "P2");
            Assert.IsTrue(s.blocks.All(b => b.presence == PresenceCondition.AgentPresent));
            Assert.AreEqual(PresenceCondition.AgentAbsent, s.training.presence, "practice is always without Alex");
            Assert.AreEqual(m_Cfg.agentPresentLayout.layoutName, s.blocks.Single().layoutName);
        }

        [Test] // Between participants: every 2 balance Alex order; every 12 cross Alex order x mug order exactly once;
               // P13 starts the table again.
        public void BetweenParticipantCounterbalancing()
        {
            (string, string) Row(int n)
            {
                var s = Plan(ConditionSelection.Both, "P" + n);
                return (s.conditionOrder, s.mugOrderLabel);
            }
            for (int start = 1; start <= 99; start += 2)
                Assert.AreEqual(2, Enumerable.Range(start, 2).Select(n => Row(n).Item1).Distinct().Count(), $"P{start}-P{start + 1}: Alex order");
            for (int start = 1; start <= 97; start += 12)
            {
                var twelve = Enumerable.Range(start, 12).Select(Row).ToList();
                Assert.AreEqual(12, twelve.Distinct().Count(), $"P{start}+: Alex order x mug order");
                Assert.AreEqual(6, twelve.Count(r => r.Item1 == "AbsentFirst"));
            }
            Assert.AreEqual(Row(1), Row(13));
            Assert.AreEqual(("AbsentFirst", "P1-N-NPC"), Row(1));
            Assert.AreEqual(1, Plan(ConditionSelection.Both, "P1").counterbalanceRow);
            Assert.AreEqual(12, Plan(ConditionSelection.Both, "P12").counterbalanceRow);
        }

        [Test] // Mug choice: the chosen mug is Owned; the other two get Neutral / AgentOwned at random (seeded, both ways)
        public void ChosenMugIsOwnedOthersRandom()
        {
            int swapped = 0;
            for (long seed = 1; seed <= 200; seed++)
            {
                long aSeed = MugAssigner.SeedFor(seed);
                Assert.AreEqual(aSeed, MugAssigner.SeedFor(seed), "deterministic");
                var roles = MugAssigner.Assign(aSeed, "C", new[] { "A", "B" });
                Assert.AreEqual(Owner.Owned, roles["C"]);
                Assert.AreNotEqual(roles["A"], roles["B"]);
                Assert.IsTrue(roles["A"] != Owner.Owned && roles["B"] != Owner.Owned);
                if (roles["A"] == Owner.AgentOwned) swapped++;
            }
            Assert.That(swapped, Is.InRange(70, 130), "both assignments occur about equally often");
        }

        [Test] // Resolving target slots after the choice never changes the trial order drawn from the seed
        public void MugChoiceKeepsTrialOrder()
        {
            var a = Gen("P5");
            var b = Gen("P5");
            var before = a.blocks.SelectMany(x => x.trials).Select(t => t.targetOwner).ToList();
            ScheduleGenerator.ResolveTargetSlots(a, o => o == Owner.Owned ? 2 : o == Owner.Neutral ? 0 : 1, i => "S" + i);
            Assert.AreEqual(before, a.blocks.SelectMany(x => x.trials).Select(t => t.targetOwner).ToList());
            Assert.AreEqual(b.blocks.SelectMany(x => x.trials).Select(t => t.targetOwner).ToList(), before, "same seed, same order");
            Assert.IsTrue(a.blocks.SelectMany(x => x.trials).All(t => t.targetSlot == (t.targetOwner == Owner.Owned ? 2 : t.targetOwner == Owner.Neutral ? 0 : 1)));
            Assert.AreEqual(a.blocks.Sum(x => x.trials.Count), b.blocks.Sum(x => x.trials.Count));
        }

        [Test] // Agent sits just behind the real table's far edge: measured depth wins over the protocol default
        public void AgentSitsBehindFarEdge()
        {
            var go = new GameObject("t");
            try
            {
                var table = go.AddComponent<TableCalibration>();
                var lc = go.AddComponent<LayoutController>();
                lc.Configure(table, new StudyMug[0], null, null, null, null, null);
                lc.tableDepth_m = 0.8f;
                var layout = m_Cfg.agentPresentLayout;
                table.Apply(new TableCalibrationData { position = Vector3.zero, method = "Debug" }, false);
                Assert.AreEqual(0.8f, lc.TableDepth, 1e-5f, "no measurement -> protocol depth");
                table.Apply(new TableCalibrationData { position = Vector3.zero, method = "Debug", depth_m = 0.6f }, false);
                Assert.AreEqual(0.6f, lc.TableDepth, 1e-5f);
                var a = lc.AgentPosition(layout);
                Assert.AreEqual(0.6f + lc.agentSeatBehindFarEdge_m, a.y, 1e-5f);
                Assert.That(lc.agentSeatBehindFarEdge_m, Is.InRange(0.1f, 0.35f), "close enough that the table hides the lower body");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test] // Placement pad: straight in front of the participant, between the hand rest and the mugs
        public void PadIsFrontCentre()
        {
            foreach (var l in new[] { m_Cfg.agentAbsentLayout, m_Cfg.agentPresentLayout })
            {
                Assert.AreEqual(0f, l.padPosition_m.x, 1e-5f, l.layoutName);
                Assert.Greater(l.padPosition_m.y - l.padSize_m.y / 2, l.handRestPosition_m.y + l.handRestSize_m.y / 2, "in front of the hand rest");
                Assert.Less(l.padPosition_m.y + l.padSize_m.y / 2, l.slots.Min(x => x.position_m.y) - 0.04f, "short of the mugs");
                Assert.IsEmpty(l.Validate());
            }
        }

        [Test] // Fingertip calibration: origin at the midpoint on the surface, +z square to the edge, away from the participant
        public void EdgeTouchCalibration()
        {
            var yaw = Quaternion.Euler(0f, 30f, 0f);
            Vector3 centre = new Vector3(1f, 0.74f, 2f), tip = Vector3.up * m_Cfg.fingertipOnTableHeight_m;
            Vector3 left = centre + yaw * new Vector3(-0.25f, 0f, 0f) + tip, right = centre + yaw * new Vector3(0.25f, 0f, 0f) + tip;
            var d = TableCalibration.FromEdgeTouches(left, right, m_Cfg.fingertipOnTableHeight_m);
            Assert.AreEqual(0f, Vector3.Distance(centre, d.position), 1e-4f, "origin = edge midpoint on the table surface");
            Assert.AreEqual(30f, d.yaw_deg, 0.01f, "square to the edge");
            Assert.AreEqual(0.5f, d.edgeSpan_m, 1e-4f);
            Assert.AreEqual("Fingertip", d.method);
        }

        [Test] // No repeats: every planned trial appears exactly once and nothing schedules extra attempts
        public void NoRepeatTrials()
        {
            var s = Gen("P1");
            var ids = s.sequence.SelectMany(b => b.trials).Select(t => t.plannedTrialId).ToList();
            Assert.AreEqual(ids.Count, ids.Distinct().Count());
            Assert.IsNull(typeof(PlannedTrial).GetMethod("CloneAsRepeat"));
            Assert.IsNull(typeof(ProtocolConfig).GetField("repeatInvalidTrials"));
            StringAssert.DoesNotContain("repeats_attempt", ResponsesCsv.Header);
        }
    }
}
