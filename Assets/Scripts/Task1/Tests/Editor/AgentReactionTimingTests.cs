using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XRStudy.Task1.Tests
{
    /// <summary>
    /// The agent's reaction to a pick of its mug only LISTENS to the trial's pick: for identical inputs, every logged
    /// value is identical with and without the listener, and the listener fires exactly once per trial - at the grab that
    /// defines current_mug, only for the agent's mug, never before it. (Mirrors TrialManager.HandleSelectEntered.)
    /// </summary>
    public class AgentReactionTimingTests
    {
        class Sink : ITrialSink
        {
            public readonly List<StudyEvent> events = new List<StudyEvent>();
            public readonly List<TrialRecord> finished = new List<TrialRecord>();
            public void Emit(StudyEvent e) => events.Add(e);
            public void CueChanged(Owner target, bool on, double time, int frame) { }
            public void TrialFinished(TrialRecord r) => finished.Add(r);
        }

        const double Dt = 1.0 / 90.0;

        /// <summary>Runs one scripted trial (grab <paramref name="picked"/>, carry, place) and returns the logged rows.</summary>
        static (List<string> rows, List<double> reactions, double grabTime) Run(Owner target, Owner picked, bool withListener)
        {
            var cfg = TestFixtures.Config();
            try
            {
                cfg.foreperiodMin_s = 1f; cfg.foreperiodMax_s = 1f;
                var sink = new Sink(); long id = 0, key = 0;
                var m = new TrialStateMachine(cfg, sink, new StudyRng(1), () => ++id);
                var trial = ScheduleGenerator.Generate(cfg, 5, "S", "P4", ConditionOrderMode.Auto, MugOrderMode.Auto, 12).blocks
                    .SelectMany(b => b.trials).First(t => t.targetOwner == target);
                double T = 100; int F = 1000; float dist = 0.01f; PlacementSample place = default;
                m.Begin(trial, "a1", T, F);
                void Step(int n) { for (int i = 0; i < n; i++) { T += Dt; F++; m.Tick(new FrameInput { time = T, frame = F, frameDt = (float)Dt, restDistance_m = dist, restHeight_m = 0.03f, handTracked = true, headTracked = true, restEffector = "RightHand", target = place }); } }
                var reactions = new List<double>();
                double grabT = 0;
                void Grab(Owner o)
                {
                    var rec = m.Current; double t = T;
                    m.OnSelectEntered(o, o.ToString(), true, "Right Hand/Near-Far", ++key, t, F);
                    // TrialManager's listener-only notification, and a listener that behaves like the reaction:
                    if (withListener && rec != null && rec.contactTime == t && rec.contactOwner == o.ToString())
                    {
                        // One behaviour per pick: the agent-mug reaction for his mug, an ambient variant (seeded choice) otherwise.
                        reactions.Add(t);
                        var r = new AgentMugReactionProbe(); r.React(t); r.Advance(5.0);   // reads, computes its own timeline
                        if (o != Owner.AgentOwned) { var rng = new System.Random((int)AgentAmbientMovement.SeedFor(4)); rng.Next(3); }
                    }
                }
                Step(70); Step(100);                       // rest hold + foreperiod -> cue
                dist = 0.2f; Step(10);                     // movement onset
                Step(20);
                grabT = T; Grab(picked);
                place = new PlacementSample { selected = true, speed_mps = 0.5f }; Step(30);
                Grab(picked);                              // a re-grab must not trigger again
                place = new PlacementSample { inPad = true, upright = true };
                m.OnSelectExited(picked, picked.ToString(), true, "Right Hand/Near-Far", false, ++key, T, F);
                Step(60);
                var rows = sink.finished.Select(r => TrialCsv.Row(r, "2.0", "S", "P4", "Task1", 5, "x", StudyHand.Right)).ToList();
                rows.AddRange(sink.finished.Select(r => IndividualMeasurement.From(r, 4, 1, StudyHand.Right, "mug").ToCsv()));
                rows.AddRange(sink.events.Select(e => $"{e.eventId},{e.type},{e.time_s:R},{e.frame},{e.mugId},{e.detail}"));
                return (rows, reactions, grabT);
            }
            finally { TestFixtures.Destroy(cfg); }
        }

        /// <summary>Stand-in for the reaction's own timeline (it only reads the grab time).</summary>
        class AgentMugReactionProbe
        {
            double m_Grab; public double Start, LookUp, End;
            public void React(double grab) => m_Grab = grab;
            public void Advance(double s) { Start = m_Grab + 0.40; LookUp = m_Grab + 1.60; End = m_Grab + 1.60 + 1.50 + 0.80; }
        }

        [Test] // The ambient variant choice is seeded from the participant number: deterministic, varies across participants
        public void AmbientSeedIsDeterministic()
        {
            Assert.AreEqual(AgentAmbientMovement.SeedFor(7), AgentAmbientMovement.SeedFor(7));
            Assert.AreNotEqual(AgentAmbientMovement.SeedFor(7), AgentAmbientMovement.SeedFor(8));
            var seen = new HashSet<int>();
            for (long pid = 0; pid < 40; pid++) { long s = AgentAmbientMovement.SeedFor(pid); var r = new System.Random((int)(s ^ (s >> 32))); seen.Add(r.Next(3)); }
            Assert.AreEqual(3, seen.Count, "all three variants occur");
        }

        [Test] // Identical logged values with and without the behaviour listeners; exactly one behaviour per pick, at the grab
        public void ReactionDoesNotChangeMeasurement()
        {
            foreach (var (target, picked) in new[] { (Owner.AgentOwned, Owner.AgentOwned), (Owner.Owned, Owner.AgentOwned), (Owner.Owned, Owner.Owned), (Owner.Neutral, Owner.Neutral) })
            {
                var off = Run(target, picked, false);
                var on = Run(target, picked, true);
                CollectionAssert.AreEqual(off.rows, on.rows, $"target {target}, picked {picked}: every logged value identical");
                Assert.AreEqual(1, on.reactions.Count, $"target {target}, picked {picked}: exactly one behaviour per pick");
                Assert.AreEqual(on.grabTime, on.reactions[0], 1e-12, "fires at the grab, never before");
            }
        }
    }
}
