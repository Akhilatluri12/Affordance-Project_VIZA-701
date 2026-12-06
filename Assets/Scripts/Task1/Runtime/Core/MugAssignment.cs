using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>One row of the role table: which mug (name, slot) has which ownership role.</summary>
    [Serializable]
    public class MugRoleEntry
    {
        public string role;          // Owned | Neutral | AgentOwned
        public string mugName;       // e.g. "blue mug with the birds"
        public string mugKey;        // the mug's fixed identity key (which physical mug it is)
        public string slot;          // Left | Center | Right
        public int slotIndex;
    }

    /// <summary>Per-trial traceability that is not part of the workbook's 34 columns.</summary>
    [Serializable]
    public class TrialTrace
    {
        public int trials_num;
        public string planned_trial_id;
        public string outcome;
        public bool valid;
    }

    /// <summary>
    /// The participant's mug choice and the random role assignment of the other two mugs, plus session information
    /// that is not a workbook column. Written as participant_metadata.json in the session folder (next to the trial
    /// file) and, for restart recovery, as &lt;participant&gt;_mug_assignment.json in the sessions root.
    /// </summary>
    [Serializable]
    public class MugAssignmentRecord
    {
        public string participantId;
        public long pid;
        public string sessionId;
        public string chosenMugName;
        public string chosenMugSlot;
        public int chosenMugSlotIndex;
        public List<MugRoleEntry> assignment = new List<MugRoleEntry>();
        public long assignmentSeed;
        public string selectionTimestampUtc;
        public double selectionTime_s;          // session monotonic clock
        public bool restored;                   // true = restored after an app restart instead of chosen again
        public string restoredFromSession = "";
        public string buildVersion;
        public string buildInfo;
        /// <summary>Room fit for the agent, from calibration: "" = fine; otherwise the warning shown to the experimenter.</summary>
        public string roomFitWarning = "";
        /// <summary>Seed of the agent's ambient-movement variant choice (from the participant number).</summary>
        public long ambientSeed;
        public List<TrialTrace> trials = new List<TrialTrace>();

        public MugRoleEntry Entry(Owner role)
        {
            foreach (var e in assignment) if (e.role == role.ToString()) return e;
            return null;
        }
    }

    /// <summary>
    /// The random part of the ownership assignment. It uses its own RNG, seeded from (but not consuming) the session
    /// seed, so the trial-order sequence is never altered.
    /// </summary>
    public static class MugAssigner
    {
        const long SeedSalt = 0x4D75674173736967;   // "MugAssig"

        /// <summary>Dedicated seed for the assignment, derived from the session seed.</summary>
        public static long SeedFor(long sessionSeed)
        {
            unchecked
            {
                ulong z = (ulong)(sessionSeed ^ SeedSalt) + 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (long)((z ^ (z >> 31)) & long.MaxValue);
            }
        }

        /// <summary>
        /// The chosen mug becomes Owned; one of the two others (at random, from <paramref name="seed"/>) becomes Neutral and
        /// the other AgentOwned. <paramref name="others"/> must be in a fixed order (e.g. by slot).
        /// </summary>
        public static Dictionary<T, Owner> Assign<T>(long seed, T chosen, IList<T> others)
        {
            if (others == null || others.Count != 2) throw new ArgumentException("Exactly two other mugs are needed.");
            var rng = new StudyRng(seed);
            bool swap = rng.NextInt(2) == 1;
            return new Dictionary<T, Owner>
            {
                [chosen] = Owner.Owned,
                [swap ? others[1] : others[0]] = Owner.Neutral,
                [swap ? others[0] : others[1]] = Owner.AgentOwned,
            };
        }

        public static string RecoveryPath(string sessionsRoot, string participantId) =>
            Path.Combine(sessionsRoot, $"{participantId}_mug_assignment.json");

        public static void SaveRecovery(string sessionsRoot, MugAssignmentRecord rec)
        {
            try
            {
                Directory.CreateDirectory(sessionsRoot);
                var path = RecoveryPath(sessionsRoot, rec.participantId);
                File.WriteAllText(path + ".tmp", JsonUtility.ToJson(rec, true));
                if (File.Exists(path)) File.Delete(path);
                File.Move(path + ".tmp", path);
            }
            catch (Exception e) { Debug.LogWarning("[Task1] Could not save the mug assignment for restart recovery: " + e.Message); }
        }

        /// <summary>
        /// Deletes the participant's saved choice (Start new, or the session ended). With <paramref name="onlySessionId"/>,
        /// only if the saved choice belongs to that session.
        /// </summary>
        public static void ClearRecovery(string sessionsRoot, string participantId, string onlySessionId = null)
        {
            try
            {
                var path = RecoveryPath(sessionsRoot, participantId);
                if (!File.Exists(path)) return;
                if (onlySessionId != null)
                {
                    var rec = JsonUtility.FromJson<MugAssignmentRecord>(File.ReadAllText(path));
                    if (rec != null && rec.sessionId != onlySessionId) return;
                }
                File.Delete(path);
            }
            catch (Exception e) { Debug.LogWarning("[Task1] Could not clear the saved mug assignment: " + e.Message); }
        }

        /// <summary>
        /// The saved assignment of this participant if their last session did not finish (the app was restarted or the
        /// session crashed/faulted); null if there is none or that session completed or was aborted by the experimenter.
        /// </summary>
        public static MugAssignmentRecord LoadRestorable(string sessionsRoot, string participantId)
        {
            try
            {
                var path = RecoveryPath(sessionsRoot, participantId);
                if (!File.Exists(path)) return null;
                var rec = JsonUtility.FromJson<MugAssignmentRecord>(File.ReadAllText(path));
                if (rec == null || rec.participantId != participantId || rec.assignment == null || rec.assignment.Count != 3) return null;
                var manifest = Path.Combine(sessionsRoot, rec.sessionId ?? "", "manifest.json");
                if (!File.Exists(manifest)) return null;
                var m = JsonUtility.FromJson<SessionManifest>(File.ReadAllText(manifest));
                // Only an unfinished session (the app was closed or crashed) can be resumed - never a completed, aborted or
                // faulted one. The experimenter still has to confirm (StudyFlowController.ResumePrompt).
                return m != null && (m.status == "InProgress" || m.status == "Interrupted") ? rec : null;
            }
            catch (Exception e) { Debug.LogWarning("[Task1] Could not read the saved mug assignment: " + e.Message); return null; }
        }
    }
}
