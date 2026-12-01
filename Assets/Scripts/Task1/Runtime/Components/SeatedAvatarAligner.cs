using UnityEngine;

namespace XRStudy.Task1
{
    /// <summary>
    /// Seats a humanoid avatar (seated idle) on its chair behind the table as a grounded, full-body figure. A few frames
    /// after every placement (<see cref="Realign"/>), it sizes the avatar so that, with the hips on the chair seat
    /// (<see cref="hipsInAnchor"/>), the feet stand on the real floor (the anchor is on the tracked floor). The size stays
    /// realistic (<see cref="minScale"/>..<see cref="maxScale"/> of the model's adult size); if that limit is reached the
    /// feet win and the hips move slightly on the seat. The real table (TableOccluder) hides the legs. Optionally the size
    /// can instead follow the participant's eye height (<see cref="matchParticipantEyeHeight"/>, off by default).
    /// The result depends only on the anchor and the floor, so the agent is the same in every block and session.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class SeatedAvatarAligner : MonoBehaviour
    {
        [Tooltip("Target hips position in the agent anchor's space (anchor = chair footprint on the floor, +z toward the participant).")]
        public Vector3 hipsInAnchor = new Vector3(0f, 0.56f, -0.02f);
        public int alignAfterFrames = 2;
        [Header("Eye level")]
        [Tooltip("Size the avatar so its eyes are at the participant's eye height (otherwise: feet on the floor).")]
        public bool matchParticipantEyeHeight = false;
        [Tooltip("Participant's eyes; empty = main camera.")]
        public Transform participantHead;
        [Tooltip("Realistic adult size: limits of the scale relative to the model.")]
        public float minScale = 0.92f, maxScale = 1.08f;
        [Tooltip("Height of the toe bones above the floor when the foot is flat (m, model size).")]
        public float toeAboveFloor_m = 0.025f;
        [Tooltip("Eye height above the head bone when the rig has no eye bones (m, at the model's own size).")]
        public float eyeAboveHeadBone_m = 0.085f;
        [Header("Lower body")]
        [Tooltip("Collapse the legs (old behaviour). Off: full body, the real table hides the legs.")]
        public bool hideLegs = false;

        Animator m_Animator;
        Vector3 m_BaseScale;
        bool m_HasBase;
        int m_Frames;
        bool m_Done;
        Transform m_LeftEye, m_RightEye;

        /// <summary>Last alignment: the eye height reached and the scale used (for logs and tests).</summary>
        public float LastEyeHeight { get; private set; } = float.NaN;
        public float LastScale { get; private set; } = 1f;
        public bool Aligned => m_Done;

        void Awake() => CacheBase();

        void CacheBase()
        {
            if (m_HasBase) return;
            m_Animator = GetComponent<Animator>();
            m_BaseScale = transform.localScale;
            m_HasBase = true;
        }

        void OnEnable() => Realign();

        /// <summary>Aligns again a few frames from now (called whenever the agent is placed).</summary>
        public void Realign() { CacheBase(); m_Frames = 0; m_Done = false; }

        void LateUpdate()
        {
            if (!m_Animator || !m_Animator.isHuman) return;
            if (hideLegs) CollapseLegs();
            if (m_Done) return;
            if (++m_Frames < alignAfterFrames) return;
            m_Done = true;
            var hips = m_Animator.GetBoneTransform(HumanBodyBones.Hips);
            var anchor = transform.parent;
            if (!hips || !anchor) return;

            Vector3 target = anchor.TransformPoint(hipsInAnchor);
            Vector3 pivot = transform.position;
            Vector3 hipsNow = hips.position;
            float k = 1f;
            float current = transform.localScale.x / Mathf.Max(1e-4f, m_BaseScale.x);
            float floorY = anchor.position.y;
            bool hasFeet = TryGetFeet(out float footNow);
            if (!matchParticipantEyeHeight && hasFeet)
            {
                // Hips on the seat and toes on the floor: hips->toes drop must equal seat height - toe height.
                float drop = hipsNow.y - footNow;
                float wantedDrop = target.y - floorY - toeAboveFloor_m * current;
                if (drop > 0.1f && wantedDrop > 0.1f)
                {
                    float total = Mathf.Clamp(current * wantedDrop / drop, minScale, maxScale);
                    k = total / current;
                    transform.localScale = m_BaseScale * total;
                }
            }
            var head = participantHead ? participantHead : (Camera.main ? Camera.main.transform : null);
            if (matchParticipantEyeHeight && head && TryGetEyes(out var eyes))
            {
                float eyeAboveHips = eyes.y - hipsNow.y;                 // at the current scale
                float wanted = head.position.y - target.y;               // hips -> participant's eyes
                if (eyeAboveHips > 0.2f && wanted > 0.2f)
                {
                    float total = Mathf.Clamp(current * wanted / eyeAboveHips, minScale, maxScale);
                    k = total / current;
                    transform.localScale = m_BaseScale * total;
                }
            }
            // Scaling about the pivot maps the hips to pivot + k (hips - pivot); then move them onto the target.
            Vector3 hipsScaled = pivot + k * (hipsNow - pivot);
            Vector3 move = target - hipsScaled;
            if (!matchParticipantEyeHeight && hasFeet)
            {
                // Feet on the floor win if the realistic-size limit was reached (the hips then sit slightly higher/lower).
                float toeAfter = pivot.y + k * (footNow - pivot.y) + move.y;
                move.y += floorY + toeAboveFloor_m * transform.localScale.x / Mathf.Max(1e-4f, m_BaseScale.x) - toeAfter;
            }
            transform.position += move;
            if (hasFeet) LastFeetHeight = pivot.y + k * (footNow - pivot.y) + move.y - floorY;

            LastScale = transform.localScale.x / Mathf.Max(1e-4f, m_BaseScale.x);
            if (TryGetEyes(out var e0))
                LastEyeHeight = target.y + k * (e0.y - hipsNow.y);       // bones update next frame; predict from this one
        }

        /// <summary>Toes (or feet) height above the floor after the last alignment (m).</summary>
        public float LastFeetHeight { get; private set; } = float.NaN;

        /// <summary>Lowest toe (or foot) bone height in world space.</summary>
        bool TryGetFeet(out float y)
        {
            y = float.PositiveInfinity;
            foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
            {
                var t = m_Animator.GetBoneTransform(b);
                if (t) y = Mathf.Min(y, t.position.y);
            }
            if (float.IsInfinity(y))
                foreach (var b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
                {
                    var t = m_Animator.GetBoneTransform(b);
                    if (t) y = Mathf.Min(y, t.position.y - 0.06f);
                }
            return !float.IsInfinity(y);
        }

        bool TryGetEyes(out Vector3 eyes)
        {
            eyes = default;
            if (!m_LeftEye && !m_RightEye)
            {
                m_LeftEye = m_Animator.GetBoneTransform(HumanBodyBones.LeftEye);
                m_RightEye = m_Animator.GetBoneTransform(HumanBodyBones.RightEye);
                var headBone = m_Animator.GetBoneTransform(HumanBodyBones.Head);
                if (!m_LeftEye && headBone) m_LeftEye = FindChild(headBone, "L_Eye") ?? FindChild(headBone, "LeftEye");
                if (!m_RightEye && headBone) m_RightEye = FindChild(headBone, "R_Eye") ?? FindChild(headBone, "RightEye");
            }
            if (m_LeftEye && m_RightEye) { eyes = (m_LeftEye.position + m_RightEye.position) * 0.5f; return true; }
            if (m_LeftEye || m_RightEye) { eyes = (m_LeftEye ? m_LeftEye : m_RightEye).position; return true; }
            var h = m_Animator.GetBoneTransform(HumanBodyBones.Head);
            if (!h) return false;
            eyes = h.position + transform.up * eyeAboveHeadBone_m * transform.lossyScale.y;
            return true;
        }

        static Transform FindChild(Transform root, string part)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != root && t.name.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0) return t;
            return null;
        }

        static readonly HumanBodyBones[] s_Legs = { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg };

        void CollapseLegs()
        {
            foreach (var b in s_Legs)
            {
                var t = m_Animator.GetBoneTransform(b);
                if (t) t.localScale = Vector3.one * 0.001f;
            }
        }
    }
}
