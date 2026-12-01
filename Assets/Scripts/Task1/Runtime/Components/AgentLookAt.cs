using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Compatibility wrapper. The agent's gaze, face and seated pose now live in <see cref="AgentIdleBehaviour"/> (on the
    /// same object); this component keeps the public API other scripts and prefabs use and forwards to it.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    [RequireComponent(typeof(AgentIdleBehaviour))]
    public class AgentLookAt : MonoBehaviour
    {
        [Tooltip("Participant's head; empty = main camera.")]
        public Transform target;

        AgentIdleBehaviour m_Idle;
        AgentIdleBehaviour Idle => m_Idle ? m_Idle : m_Idle = GetComponent<AgentIdleBehaviour>();

        void Awake() { if (Idle && target) Idle.participantHead = target; }

        public bool LookingAtParticipant => Idle && Idle.LookingAtParticipant;
        public int BlinkShapes => Idle ? Idle.BlinkShapes : 0;
        public int ExpressionShapes => Idle ? Idle.ExpressionShapes : 0;

        /// <summary>The real table's far edge (centre, on the table top) and the agent's facing.</summary>
        public void SetTable(Vector3 farEdgeCentreOnTop, Quaternion facing) { if (Idle) Idle.SetTable(farEdgeCentreOnTop, facing); }

        /// <summary>A trial is ready (hand on the oval, before the cue): the agent eases into its fixed response-window state.</summary>
        public void RestartSequence() { if (Idle) Idle.EnterReady(); }
    }
}
