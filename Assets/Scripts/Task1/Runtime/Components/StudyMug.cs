using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace XRStudy.Task1
{
    /// <summary>
    /// One matched virtual mug. Pivot at the base centre; handle along local +x; identity sticker on local −z
    /// (faces the participant at yaw 0). All mugs share geometry, colliders, physics, attach settings, contact
    /// volume, hover and cue; only the colour, label and shape differ (spec FR-04).
    /// Touch task: kinematic and not grabbable (contact is geometric, so a touch never moves a mug).
    /// Pick & place: grabbable with the designated hand (near only) and physically resting on the table.
    /// </summary>
    [RequireComponent(typeof(OwnershipTag))]
    public class StudyMug : MonoBehaviour
    {
        [Header("Geometry (metres, local)")]
        [SerializeField] float m_BodyRadius = 0.04f;
        [SerializeField] float m_BodyHeight = 0.10f;
        [SerializeField] Vector3 m_HandleCenter = new Vector3(0.056f, 0.05f, 0f);
        [SerializeField] Vector3 m_HandleHalfSize = new Vector3(0.016f, 0.026f, 0.007f);

        [Header("Visuals")]
        [SerializeField] Renderer[] m_BodyRenderers;
        [SerializeField] Renderer[] m_CueRenderers;
        [SerializeField] TextMeshPro m_Label;
        [SerializeField] Renderer m_ShapeDiamond;
        [SerializeField] Renderer m_ShapeTriangle;
        [SerializeField] Renderer m_ShapeSquare;

        OwnershipTag m_Tag;
        XRGrabInteractable m_Grab;
        Rigidbody m_Body;
        Vector3 m_LastPos;
        Quaternion m_LastRot;
        bool m_HasLast;
        MaterialPropertyBlock m_Mpb;
        Color m_BaseColor = Color.white;
        [SerializeField] Transform m_ModelRoot;          // holds the identity's mug model, if any
        [SerializeField] Renderer[] m_PlainRenderers;    // the plain mug (shown when no model is assigned)
        bool m_UsingModel;
        Transform m_PracticeRoot;                        // plain practice shape (cube / ball / cylinder), if shown
        bool m_Practice;
        public bool ShowingPracticeShape => m_Practice;
        static readonly int k_EmissiveFactor = Shader.PropertyToID("emissiveFactor");
        bool m_Hover, m_Cue;
        Color m_CueColor = Color.yellow;
        float m_CueIntensity = 2f;
        Coroutine m_Flash;
        static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int k_EmissionColor = Shader.PropertyToID("_EmissionColor");

        public OwnershipTag Tag => m_Tag ? m_Tag : m_Tag = GetComponent<OwnershipTag>();
        /// <summary>Current ownership role. A property of this mug object: it moves with the mug, never with a slot.</summary>
        public Owner Owner => Tag.Owner;
        public string Label => Tag.Label;
        /// <summary>
        /// The mug's fixed identity (which physical mug it is: model, colour, name), keyed by the visual it was built
        /// with. Never changes during a session; the role (<see cref="Owner"/>) is assigned separately.
        /// </summary>
        public Owner IdentityKey { get { InitIdentity(); return m_IdentityKey; } }
        /// <summary>Descriptive name of this mug, e.g. "blue mug with the birds".</summary>
        public string DisplayName { get; private set; } = "";
        public bool RoleAssigned { get; private set; }
        Owner m_IdentityKey;
        bool m_IdentityInit;
        void InitIdentity() { if (!m_IdentityInit) { m_IdentityKey = Tag.Owner; m_IdentityInit = true; } }

        /// <summary>Assigns this mug's ownership role (after the participant's mug choice). Look and slot are unchanged.</summary>
        public void AssignRole(Owner role, string roleLabel)
        {
            InitIdentity();
            Tag.Owner = role;
            Tag.Label = roleLabel;
            RoleAssigned = true;
        }

        /// <summary>Back to the provisional role (= identity) used before the choice, e.g. for practice.</summary>
        public void ClearRole(string identityLabel)
        {
            InitIdentity();
            Tag.Owner = m_IdentityKey;
            Tag.Label = identityLabel;
            RoleAssigned = false;
        }
        public float BodyRadius => m_BodyRadius;
        public float BodyHeight => m_BodyHeight;
        public bool Hovered => m_Hover;
        public XRGrabInteractable Grab => m_Grab ? m_Grab : m_Grab = GetComponent<XRGrabInteractable>();
        public Rigidbody Body => m_Body ? m_Body : m_Body = GetComponent<Rigidbody>();
        public bool IsSelected => Grab && Grab.isSelected;
        public bool Grabbable { get; private set; }
        public bool IsResetting { get; private set; }
        /// <summary>Linear speed (m/s) and angular speed (deg/s) from pose deltas, valid for kinematic and dynamic mugs.</summary>
        public float Speed { get; private set; }
        public float AngularSpeedDeg { get; private set; }

        /// <summary>Switches between the touch task (fixed, not grabbable) and pick & place (grabbable, physical).</summary>
        public void SetGrabbable(bool on)
        {
            Grabbable = on;
            if (Grab) Grab.enabled = on;
            if (Body)
            {
                Body.isKinematic = !on;
                Body.useGravity = on;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            transform.GetPositionAndRotation(out var p, out var r);
            if (m_HasLast && dt > 1e-5f)
            {
                Speed = (p - m_LastPos).magnitude / dt;
                AngularSpeedDeg = Quaternion.Angle(m_LastRot, r) / dt;
            }
            m_LastPos = p; m_LastRot = r; m_HasLast = true;
        }

        /// <summary>
        /// Safe reset (spec section 10): cancel any selection through the interaction system, freeze, zero the
        /// velocities, move to the slot, then restore normal interaction. Never teleports a selected mug.
        /// </summary>
        public IEnumerator SafeReset(XRInteractionManager manager, Pose slot)
        {
            IsResetting = true;
            if (IsSelected && manager) manager.CancelInteractableSelection((IXRSelectInteractable)Grab);
            int guard = 0;
            while (IsSelected && guard++ < 30) yield return null;
            if (IsSelected) { IsResetting = false; yield break; }
            bool wasGrabbable = Grabbable;
            if (Grab) Grab.enabled = false;
            if (Body)
            {
                if (!Body.isKinematic) { Body.linearVelocity = Vector3.zero; Body.angularVelocity = Vector3.zero; }
                Body.isKinematic = true;
            }
            transform.SetPositionAndRotation(slot.position, slot.rotation);
            if (Body) { Body.position = slot.position; Body.rotation = slot.rotation; }
            m_HasLast = false;
            SetHover(false);
            yield return new WaitForFixedUpdate();
            SetGrabbable(wasGrabbable);
            if (Body && !Body.isKinematic) Body.Sleep();
            IsResetting = false;
        }

        public void ConfigureVisuals(Renderer[] body, Renderer[] cue, TextMeshPro label, Renderer diamond, Renderer triangle, Renderer square)
        {
            m_BodyRenderers = body; m_CueRenderers = cue; m_Label = label;
            m_ShapeDiamond = diamond; m_ShapeTriangle = triangle; m_ShapeSquare = square;
        }

        /// <summary>
        /// Identity = owner, label and look. With a model, the model replaces the plain mug's renderers; the
        /// colliders, contact volume, cue ring and physics of the matched prefab are unchanged.
        /// </summary>
        public void ApplyIdentity(OwnershipVisual v)
        {
            m_Practice = false;
            if (m_PracticeRoot) m_PracticeRoot.gameObject.SetActive(false);
            if (m_ModelRoot) m_ModelRoot.gameObject.SetActive(true);
            SetHandleColliders(true);
            // The visual defines the mug's identity. The role is set by AssignRole and is kept when the look is re-applied.
            if (!m_IdentityInit) { m_IdentityKey = v.owner; m_IdentityInit = true; }
            else if (v.owner != m_IdentityKey) m_IdentityKey = v.owner;
            DisplayName = v.Describe();
            if (!RoleAssigned) { Tag.Owner = v.owner; Tag.Label = v.label; }
            gameObject.name = "Mug_" + v.label;
            m_BaseColor = v.color;
            ApplyModel(v.model);
            var sticker = m_Label ? m_Label.transform.parent : null;
            if (sticker) sticker.gameObject.SetActive(!m_UsingModel || v.showSticker);
            if (m_Label) m_Label.text = v.label;
            Color shapeColor = Color.Lerp(v.color, Color.black, 0.25f);
            SetShape(m_ShapeDiamond, v.shape == MugShape.Diamond, shapeColor);
            SetShape(m_ShapeTriangle, v.shape == MugShape.Triangle, shapeColor);
            SetShape(m_ShapeSquare, v.shape == MugShape.Square, shapeColor);
            RefreshBody();
            SetCue(false, m_CueColor, m_CueIntensity);
        }

        void ApplyModel(GameObject model)
        {
            if (m_PlainRenderers == null || m_PlainRenderers.Length == 0) m_PlainRenderers = m_BodyRenderers;
            if (!m_ModelRoot)
            {
                var t = transform.Find("Model");
                if (!t) { t = new GameObject("Model").transform; t.SetParent(transform, false); }
                m_ModelRoot = t;
            }
            bool same = model && m_ModelRoot.childCount == 1 && m_ModelRoot.GetChild(0).name == model.name;
            if (!same)
            {
                for (int i = m_ModelRoot.childCount - 1; i >= 0; i--)
                {
                    var c = m_ModelRoot.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
                }
                if (model)
                {
                    var inst = Instantiate(model, m_ModelRoot, false);
                    inst.name = model.name;
                    foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                        if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
                }
            }
            m_UsingModel = model != null;
            foreach (var r in m_PlainRenderers) if (r) r.enabled = !m_UsingModel;
            m_BodyRenderers = m_UsingModel ? m_ModelRoot.GetComponentsInChildren<Renderer>(true) : m_PlainRenderers;
            foreach (var r in m_BodyRenderers)
            {
                if (!r) continue;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        /// <summary>
        /// Practice: shows a plain shape (cube, ball or cylinder) instead of the mug. Owner, slot, grab collider,
        /// contact volume and physics stay the mug's; the invisible handle collider is switched off. ApplyIdentity
        /// brings the mug back.
        /// </summary>
        public void ShowPracticeShape(PracticeShape shape)
        {
            m_Practice = true;
            gameObject.name = "Practice_" + shape.shapeName;
            if (!m_PracticeRoot)
            {
                m_PracticeRoot = new GameObject("PracticeShape").transform;
                m_PracticeRoot.SetParent(transform, false);
            }
            for (int i = m_PracticeRoot.childCount - 1; i >= 0; i--) Destroy(m_PracticeRoot.GetChild(i).gameObject);
            GameObject visual;
            if (shape.model) visual = Instantiate(shape.model, m_PracticeRoot, false);
            else
            {
                // Sized to sit inside the mug's 8 cm x 10 cm grab/contact volume, base on the table.
                PrimitiveType type = shape.kind == PracticeShapeKind.Sphere ? PrimitiveType.Sphere
                    : shape.kind == PracticeShapeKind.Cylinder ? PrimitiveType.Cylinder : PrimitiveType.Cube;
                visual = GameObject.CreatePrimitive(type);
                visual.transform.SetParent(m_PracticeRoot, false);
                switch (shape.kind)
                {
                    case PracticeShapeKind.Sphere:
                        visual.transform.localScale = Vector3.one * 0.08f; visual.transform.localPosition = new Vector3(0f, 0.04f, 0f); break;
                    case PracticeShapeKind.Cylinder:
                        visual.transform.localScale = new Vector3(0.075f, 0.045f, 0.075f); visual.transform.localPosition = new Vector3(0f, 0.045f, 0f); break;
                    default:
                        visual.transform.localScale = Vector3.one * 0.065f; visual.transform.localPosition = new Vector3(0f, 0.0325f, 0f); break;
                }
                var src = m_PlainRenderers != null && m_PlainRenderers.Length > 0 && m_PlainRenderers[0] ? m_PlainRenderers[0].sharedMaterial : null;
                var rend = visual.GetComponent<Renderer>();
                if (src) rend.sharedMaterial = new Material(src) { name = "Practice_" + shape.shapeName };
                rend.sharedMaterial.SetColor(k_BaseColor, shape.color);
            }
            visual.name = shape.shapeName;
            foreach (var col in visual.GetComponentsInChildren<Collider>(true)) Destroy(col);
            m_PracticeRoot.gameObject.SetActive(true);
            if (m_ModelRoot) m_ModelRoot.gameObject.SetActive(false);
            if (m_PlainRenderers == null || m_PlainRenderers.Length == 0) m_PlainRenderers = m_BodyRenderers;
            foreach (var r in m_PlainRenderers) if (r) r.enabled = false;
            var sticker = m_Label ? m_Label.transform.parent : null;
            if (sticker) sticker.gameObject.SetActive(false);
            SetShape(m_ShapeDiamond, false, Color.clear);
            SetShape(m_ShapeTriangle, false, Color.clear);
            SetShape(m_ShapeSquare, false, Color.clear);
            SetHandleColliders(false);
            m_UsingModel = true;
            m_BodyRenderers = m_PracticeRoot.GetComponentsInChildren<Renderer>(true);
            foreach (var r in m_BodyRenderers) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            m_BaseColor = shape.color;
            m_Hover = false;
            RefreshBody();
            SetCue(false, m_CueColor, m_CueIntensity);
        }

        void SetHandleColliders(bool on)
        {
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (c.gameObject.name.StartsWith("Handle")) c.enabled = on;
        }

        void SetShape(Renderer r, bool on, Color c)
        {
            if (!r) return;
            r.enabled = on;
            m_Mpb ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(m_Mpb);
            m_Mpb.SetColor(k_BaseColor, c);
            r.SetPropertyBlock(m_Mpb);
        }

        /// <summary>Same cue effect, size and intensity for every mug; timing is owned by the state machine.</summary>
        public void SetCue(bool on, Color color, float intensity)
        {
            m_Cue = on; m_CueColor = color; m_CueIntensity = intensity;
            if (m_Flash != null) { StopCoroutine(m_Flash); m_Flash = null; }
            PaintCue(on, color, intensity);
        }

        void PaintCue(bool on, Color color, float intensity)
        {
            if (m_CueRenderers == null) return;
            m_Mpb ??= new MaterialPropertyBlock();
            foreach (var r in m_CueRenderers)
            {
                if (!r) continue;
                r.GetPropertyBlock(m_Mpb);
                // Halo renderers use a transparent material: keep them translucent; rings stay opaque.
                float alpha = r.gameObject.name.Contains("Halo") ? 0.35f : 1f;
                m_Mpb.SetColor(k_BaseColor, new Color(color.r, color.g, color.b, alpha));
                m_Mpb.SetColor(k_EmissionColor, color * intensity);
                r.SetPropertyBlock(m_Mpb);
                r.enabled = on;
            }
        }

        /// <summary>Hover highlight: identical brightening for all mugs.</summary>
        public void SetHover(bool hover)
        {
            if (m_Hover == hover) return;
            m_Hover = hover;
            RefreshBody();
        }

        void RefreshBody()
        {
            if (m_BodyRenderers == null) return;
            m_Mpb ??= new MaterialPropertyBlock();
            if (m_UsingModel)
            {
                // Keep the model's own artwork; hover adds the same soft glow to every mug.
                foreach (var r in m_BodyRenderers)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(m_Mpb);
                    var glow = m_Hover ? new Color(0.18f, 0.18f, 0.18f) : Color.black;
                    m_Mpb.SetColor(k_EmissiveFactor, glow);
                    m_Mpb.SetColor(k_EmissionColor, glow);
                    r.SetPropertyBlock(m_Mpb);
                }
                return;
            }
            Color c = m_Hover ? Color.Lerp(m_BaseColor, Color.white, 0.35f) : m_BaseColor;
            foreach (var r in m_BodyRenderers)
            {
                if (!r) continue;
                r.GetPropertyBlock(m_Mpb);
                m_Mpb.SetColor(k_BaseColor, c);
                m_Mpb.SetColor(k_EmissionColor, m_Hover ? m_BaseColor * 0.25f : Color.black);
                r.SetPropertyBlock(m_Mpb);
            }
        }

        /// <summary>Short coloured ring flash (training feedback). Restores the cue state afterwards.</summary>
        public void Flash(Color color, float seconds)
        {
            if (!isActiveAndEnabled) return;
            if (m_Flash != null) StopCoroutine(m_Flash);
            m_Flash = StartCoroutine(FlashRoutine(color, seconds));
        }

        IEnumerator FlashRoutine(Color color, float seconds)
        {
            PaintCue(true, color, m_CueIntensity);
            yield return new WaitForSecondsRealtime(seconds);
            PaintCue(m_Cue, m_CueColor, m_CueIntensity);
            m_Flash = null;
        }

        /// <summary>Reset-to-slot: snaps the mug back to its slot pose (base on the table plane).</summary>
        public void ResetToSlot(Pose slot)
        {
            if (Body && !Body.isKinematic) { Body.linearVelocity = Vector3.zero; Body.angularVelocity = Vector3.zero; }
            transform.SetPositionAndRotation(slot.position, slot.rotation);
            if (Body) { Body.position = slot.position; Body.rotation = slot.rotation; }
            m_HasLast = false;
            SetHover(false);
        }

        /// <summary>
        /// Signed-free distance (≥ 0) from a world point to the mug's solid geometry (body cylinder + handle box).
        /// Contact = distance ≤ padding, so the contact volume is slightly larger than the visible mug.
        /// </summary>
        public float DistanceTo(Vector3 worldPoint)
        {
            Vector3 p = transform.InverseTransformPoint(worldPoint);
            float radial = Mathf.Max(0f, new Vector2(p.x, p.z).magnitude - m_BodyRadius);
            float vertical = Mathf.Max(0f, Mathf.Max(-p.y, p.y - m_BodyHeight));
            float body = Mathf.Sqrt(radial * radial + vertical * vertical);
            if (m_Practice) return body;   // practice shapes have no handle
            Vector3 d = p - m_HandleCenter;
            Vector3 q = new Vector3(Mathf.Max(0f, Mathf.Abs(d.x) - m_HandleHalfSize.x), Mathf.Max(0f, Mathf.Abs(d.y) - m_HandleHalfSize.y),
                Mathf.Max(0f, Mathf.Abs(d.z) - m_HandleHalfSize.z));
            return Mathf.Min(body, q.magnitude);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(new Vector3(0, m_BodyHeight * 0.5f, 0), new Vector3(m_BodyRadius * 2f, m_BodyHeight, m_BodyRadius * 2f));
            Gizmos.DrawWireCube(m_HandleCenter, m_HandleHalfSize * 2f);
        }
    }
}
