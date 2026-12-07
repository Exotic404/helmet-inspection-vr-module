using UnityEngine;

namespace HelmetInspection
{
    /// <summary>
    /// Lives on a defect's confirmation-rim renderer (the DefectHotspot "halo").
    /// When DefectHotspot shows the rim, this starts the surface ring's short draw-in and
    /// raises a small numbered tag ("D07") on a leader line above the defect.
    /// The tag follows the helmet when it is picked up, always faces the viewer, and is
    /// removed when the rim is hidden again (RESET). It never changes scan logic.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DefectMarkerAnimator : MonoBehaviour
    {
        static readonly int RevealStartId = Shader.PropertyToID("_RevealStart");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static Mesh s_Quad;

        [SerializeField] Renderer ring;
        [SerializeField] DefectHotspot hotspot;
        [SerializeField] Material badgeMaterial;
        [SerializeField] Material leaderMaterial;
        [SerializeField] string label = "D00";
        [SerializeField, Min(0.01f)] float tagHeight = 0.04f;
        [SerializeField] float tagDelay = 0.3f;
        [SerializeField, Tooltip("Seconds the tag stays up after the defect is confirmed.")] float announceTime = 3.5f;
        [SerializeField, Tooltip("Gaze cone (degrees) that brings a found tag back.")] float gazeAngle = 12f;

        MaterialPropertyBlock m_Block;
        bool m_WasShown;
        float m_Visible;
        float m_ShownAt;
        GameObject m_Tag;
        Transform m_Badge;
        Transform m_Leader;
        MeshRenderer m_BadgeRenderer;
        MeshRenderer m_LeaderRenderer;
        TMPro.TextMeshPro m_Text;

        public string Label => label;

        void LateUpdate()
        {
            if (ring == null)
                return;
            var shown = ring.enabled;
            if (shown && !m_WasShown)
                OnShown();
            else if (!shown && m_WasShown)
                OnHidden();
            m_WasShown = shown;
            if (shown)
                UpdateTag(Camera.main, Time.timeSinceLevelLoad - m_ShownAt, Time.deltaTime);
        }

        void OnDisable()
        {
            if (m_Tag != null)
                Destroy(m_Tag);
            m_Tag = null;
            m_WasShown = false;
        }

        void OnShown()
        {
            m_ShownAt = Time.timeSinceLevelLoad;
            m_Visible = 0f;
            m_Block ??= new MaterialPropertyBlock();
            ring.GetPropertyBlock(m_Block);
            m_Block.SetFloat(RevealStartId, m_ShownAt);
            ring.SetPropertyBlock(m_Block);
        }

        void OnHidden()
        {
            if (m_Tag != null)
                Destroy(m_Tag);
            m_Tag = null;
        }

        /// <summary>Builds the tag immediately (used by editor previews as well as at runtime).</summary>
        public void EnsureTag()
        {
            if (m_Tag != null)
                return;
            m_Tag = new GameObject("Finding Tag " + label);
            m_Tag.hideFlags = HideFlags.DontSave;

            m_Leader = new GameObject("Leader").transform;
            m_Leader.SetParent(m_Tag.transform, false);
            m_Leader.gameObject.AddComponent<MeshFilter>().sharedMesh = Quad();
            m_LeaderRenderer = m_Leader.gameObject.AddComponent<MeshRenderer>();
            Configure(m_LeaderRenderer, leaderMaterial);

            m_Badge = new GameObject("Badge").transform;
            m_Badge.SetParent(m_Tag.transform, false);
            m_Badge.gameObject.AddComponent<MeshFilter>().sharedMesh = Quad();
            m_BadgeRenderer = m_Badge.gameObject.AddComponent<MeshRenderer>();
            Configure(m_BadgeRenderer, badgeMaterial);

            var text = new GameObject("Label");
            text.transform.SetParent(m_Badge, false);
            m_Text = text.AddComponent<TMPro.TextMeshPro>();
            m_Text.text = label;
            m_Text.fontSize = 10f;
            m_Text.fontStyle = TMPro.FontStyles.Bold;
            m_Text.alignment = TMPro.TextAlignmentOptions.Center;
            m_Text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            m_Text.color = Color.white;
            m_Text.rectTransform.sizeDelta = new Vector2(3f, 1.2f);
            m_Text.raycastTarget = false;
        }

        static void Configure(MeshRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        /// <summary>Positions the tag. <paramref name="age"/> is seconds since the defect was confirmed.
        /// The tag is shown right after confirmation, then only while the viewer looks at this defect,
        /// and never for defects on the far side of the helmet (keeps the shell readable).</summary>
        public void UpdateTag(Camera viewer, float age, float deltaTime)
        {
            if (hotspot == null || badgeMaterial == null || leaderMaterial == null)
                return;
            var anchor = hotspot.MeasuredCenter;
            var normal = hotspot.ScannerNormal;
            var eye = viewer != null ? viewer.transform.position : anchor + normal;
            var toEye = eye - anchor;
            var faceDot = Vector3.Dot(normal, toEye.normalized);
            var target = 0f;
            if (age >= tagDelay && faceDot > 0.05f)
            {
                var recent = age < tagDelay + announceTime;
                var gazed = viewer != null && toEye.magnitude < 1.4f &&
                            Vector3.Angle(viewer.transform.forward, -toEye) < gazeAngle;
                target = recent || gazed ? 1f : 0f;
            }
            m_Visible = deltaTime <= 0f ? target : Mathf.MoveTowards(m_Visible, target, deltaTime * 4f);
            if (m_Visible <= 0.001f)
            {
                if (m_Tag != null) m_Tag.SetActive(false);
                return;
            }
            EnsureTag();
            m_Tag.SetActive(true);
            var grow = Mathf.SmoothStep(0f, 1f, m_Visible);

            var top = anchor + normal * (tagHeight * grow) + Vector3.up * (0.008f * grow);
            var viewPos = viewer != null ? viewer.transform.position : top - Vector3.forward;
            var toViewer = viewPos - top;
            if (toViewer.sqrMagnitude < 1e-6f) toViewer = -Vector3.forward;
            var facing = Quaternion.LookRotation(-toViewer.normalized, Vector3.up);

            // Badge: 26 x 13 mm, scales in; label text 8.5 mm tall.
            m_Badge.SetPositionAndRotation(top, facing);
            m_Badge.localScale = new Vector3(0.026f, 0.013f, 1f) * grow;
            m_Text.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            m_Text.transform.localScale = new Vector3(0.0085f / 0.026f, 0.0085f / 0.013f, 1f);

            // Leader: a 1.6 mm wide strip from just above the surface to the badge, turned to face the viewer.
            var start = anchor + normal * 0.002f;
            var end = top - (top - start).normalized * 0.0065f;
            var axis = end - start;
            var length = axis.magnitude;
            if (length > 0.001f)
            {
                var mid = (start + end) * 0.5f;
                var side = Vector3.Cross(axis, viewPos - mid);
                if (side.sqrMagnitude < 1e-8f) side = Vector3.Cross(axis, Vector3.up);
                var faceNormal = Vector3.Cross(side, axis).normalized;
                m_Leader.SetPositionAndRotation(mid, Quaternion.LookRotation(-faceNormal, axis.normalized));
                m_Leader.localScale = new Vector3(0.0013f, length, 1f);
                m_Leader.gameObject.SetActive(true);
            }
            else
            {
                m_Leader.gameObject.SetActive(false);
            }

            m_Block ??= new MaterialPropertyBlock();
            ring.GetPropertyBlock(m_Block);
            var color = m_Block.GetColor(BaseColorId);
            if (color.a <= 0f) color = new Color(0.22f, 1f, 0.48f, 1f);
            var tagBlock = new MaterialPropertyBlock();
            tagBlock.SetColor("_BorderColor", new Color(color.r, color.g, color.b, 1f));
            tagBlock.SetFloat(FadeId, grow);
            m_BadgeRenderer.SetPropertyBlock(tagBlock);
            m_LeaderRenderer.SetPropertyBlock(tagBlock);
            m_Text.alpha = grow;
        }

        static Mesh Quad()
        {
            if (s_Quad != null)
                return s_Quad;
            s_Quad = new Mesh { name = "Finding Tag Quad", hideFlags = HideFlags.DontSave };
            s_Quad.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
            });
            s_Quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            s_Quad.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
            s_Quad.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            s_Quad.RecalculateBounds();
            return s_Quad;
        }

#if UNITY_EDITOR
        public void SetEditorReferences(Renderer rimRenderer, DefectHotspot owner, Material badge, Material leader, string tagLabel)
        {
            ring = rimRenderer;
            hotspot = owner;
            badgeMaterial = badge;
            leaderMaterial = leader;
            label = tagLabel;
        }

        /// <summary>Editor preview helper: shows the finished tag without waiting for Play Mode.</summary>
        public void ShowTagForPreview(Camera viewer)
        {
            UpdateTag(viewer, tagDelay + 1f, 0f);
        }

        public void DestroyPreviewTag()
        {
            if (m_Tag != null)
                DestroyImmediate(m_Tag);
            m_Tag = null;
        }
#endif
    }
}
