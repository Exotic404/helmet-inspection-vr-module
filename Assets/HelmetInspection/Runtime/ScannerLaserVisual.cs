using System.Collections.Generic;
using UnityEngine;

namespace HelmetInspection
{
    /// <summary>
    /// Presentation only: draws INS-01's cross-laser the way a handheld metrology scanner looks.
    /// Two faint laser sheets leave the projector and paint a bright laser cross where they meet a
    /// surface, with a soft glow at the aim point and, while the trigger is held, a sweeping scan line.
    /// Geometry follows the scanner's own beam (its LineRenderer end point), so aiming and scan
    /// acquisition are unchanged. Turns cyan and pulses when the beam is locked on an open finding.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ScannerLaserVisual : MonoBehaviour
    {
        [SerializeField] InspectionScanner scanner;
        [SerializeField] LineRenderer beam;
        [SerializeField] Transform beamOrigin;
        [SerializeField] Color laserColor = new Color(0.28f, 0.55f, 1f, 1f);
        [SerializeField] Color lockedColor = new Color(0.35f, 1f, 0.95f, 1f);
        [SerializeField, Range(2f, 20f)] float fanHalfAngle = 7.5f;
        [SerializeField] float lineWidth = 0.0018f;
        [SerializeField] float surfaceSnap = 0.03f;

        readonly List<Vector3> m_Vertices = new List<Vector3>(64);
        readonly List<Vector4> m_Uvs = new List<Vector4>(64);
        readonly List<Color> m_Colors = new List<Color>(64);
        readonly List<int> m_Indices = new List<int>(96);
        readonly RaycastHit[] m_Hits = new RaycastHit[16];
        Mesh m_Mesh;
        float m_Lock;

        void Awake() => EnsureMesh();

        void EnsureMesh()
        {
            if (m_Mesh != null) return;
            m_Mesh = new Mesh { name = "INS-01 laser", hideFlags = HideFlags.DontSave };
            m_Mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = m_Mesh;
            if (scanner == null) scanner = GetComponentInParent<InspectionScanner>();
        }

        /// <summary>Builds the laser geometry immediately (editor review renders, outside play mode).</summary>
        public void RebuildNow()
        {
            EnsureMesh();
            LateUpdate();
        }

        void OnDestroy()
        {
            if (m_Mesh == null) return;
            if (Application.isPlaying) Destroy(m_Mesh); else DestroyImmediate(m_Mesh);
        }

        void LateUpdate()
        {
            if (m_Mesh == null) EnsureMesh();
            m_Vertices.Clear();
            m_Uvs.Clear();
            m_Colors.Clear();
            m_Indices.Clear();
            if (beam != null && beamOrigin != null && beam.positionCount >= 2)
                Build();
            m_Mesh.Clear();
            m_Mesh.SetVertices(m_Vertices);
            m_Mesh.SetUVs(0, m_Uvs);
            m_Mesh.SetColors(m_Colors);
            m_Mesh.SetTriangles(m_Indices, 0, false);
            m_Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 8f);
        }

        void Build()
        {
            var start = beam.GetPosition(0);
            var end = beam.GetPosition(1);
            var delta = end - start;
            var distance = delta.magnitude;
            if (distance < 0.005f) return;
            var dir = delta / distance;

            var locked = scanner != null &&
                         scanner.TryGetScanTarget(beamOrigin.position, beamOrigin.forward, out _);
            m_Lock = Mathf.MoveTowards(m_Lock, locked ? 1f : 0f, Time.unscaledDeltaTime * 6f);
            var held = scanner != null && scanner.IsTriggerHeld;
            var pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 9f) * m_Lock;
            var color = Color.Lerp(laserColor, lockedColor, m_Lock);

            // Surface under the laser: the scanner's beam already stops on physics or on a locked
            // finding; sample its normal so the projected cross lies on the shell.
            var normal = -dir;
            var onSurface = locked;
            // The scanner already measured the surface (a helmet's real shell rather than its box collider).
            if (!locked && scanner != null && scanner.TryGetBeamSurface(out var surfacePoint, out var surfaceNormal) &&
                Vector3.Distance(surfacePoint, end) < 0.002f)
            {
                normal = surfaceNormal;
                onSurface = true;
            }
            var count = onSurface && !locked ? 0 : Physics.RaycastNonAlloc(start, dir, m_Hits, distance + surfaceSnap, ~0, QueryTriggerInteraction.Ignore);
            var best = float.PositiveInfinity;
            for (var i = 0; i < count; ++i)
            {
                var hit = m_Hits[i];
                if (scanner != null && hit.collider.transform.IsChildOf(scanner.transform)) continue;
                var gap = Mathf.Abs(hit.distance - distance);
                if (gap <= surfaceSnap && gap < best)
                {
                    best = gap;
                    normal = hit.normal;
                    onSurface = true;
                }
            }
            if (Vector3.Dot(normal, dir) > -0.2f) normal = -dir; // grazing hits: keep the cross readable

            var right = Vector3.ProjectOnPlane(beamOrigin.right, dir).normalized;
            var up = Vector3.Cross(dir, right);
            var spread = Mathf.Clamp(distance * Mathf.Tan(fanHalfAngle * Mathf.Deg2Rad), 0.01f, 0.075f);
            var sheetAlpha = onSurface ? 0.07f + 0.05f * m_Lock + (held ? 0.05f : 0f) : 0.03f;

            // 1) laser sheets: thin at the window, fanning out to the cross on the surface
            Sheet(start, end, right, spread, color, sheetAlpha);
            Sheet(start, end, up, spread, color, sheetAlpha);
            // 2) faint centre guide so the aim point stays easy to follow
            Strip(start, end, up, 0.0016f, color, 0.22f, 0f, 3f, fadeIn: true);
            Strip(start, end, right, 0.0016f, color, 0.22f, 0f, 3f, fadeIn: true);

            if (!onSurface) return;
            var lift = end + normal * 0.0012f;
            var a = Vector3.Cross(Vector3.Cross(dir, right), normal).normalized;   // sheet 1 on the surface
            var b = Vector3.Cross(Vector3.Cross(dir, up), normal).normalized;      // sheet 2 on the surface
            if (a.sqrMagnitude < 0.5f || b.sqrMagnitude < 0.5f) return;
            var across = Vector3.Cross(normal, a);
            var acrossB = Vector3.Cross(normal, b);
            var bright = (1.1f + 0.6f * m_Lock + (held ? 0.4f : 0f)) * pulse;
            // 3) the projected laser cross: hot thin core + soft halo
            Strip(lift - a * spread, lift + a * spread, across, lineWidth, color, bright, 3.5f, 16f);
            Strip(lift - b * spread, lift + b * spread, acrossB, lineWidth, color, bright, 3.5f, 16f);
            Strip(lift - a * spread, lift + a * spread, across, lineWidth * 6f, color, 0.22f * bright, 3.5f, 4f);
            Strip(lift - b * spread, lift + b * spread, acrossB, lineWidth * 6f, color, 0.22f * bright, 3.5f, 4f);
            // 4) aim glow
            var g = 0.010f + 0.006f * m_Lock;
            Strip(lift - a * g, lift + a * g, across, g * 2f, color, 0.55f + 0.5f * m_Lock, 4f, 4f);
            // 5) scanning sweep while the trigger is held
            if (held)
            {
                var s = Mathf.Sin(Time.unscaledTime * 5.5f) * spread * 0.75f;
                var c = lift + b * s;
                Strip(c - a * spread * 0.8f, c + a * spread * 0.8f, across, lineWidth * 1.4f, color, 0.9f, 3f, 14f);
            }
        }

        void Sheet(Vector3 start, Vector3 end, Vector3 side, float halfWidth, Color color, float alpha)
        {
            var i = m_Vertices.Count;
            Add(start - side * 0.0015f, new Vector4(0f, 0f, 0f, 3f), color, 0f);
            Add(start + side * 0.0015f, new Vector4(0f, 1f, 0f, 3f), color, 0f);
            Add(end + side * halfWidth, new Vector4(1f, 1f, 0f, 3f), color, alpha);
            Add(end - side * halfWidth, new Vector4(1f, 0f, 0f, 3f), color, alpha);
            Quad(i);
        }

        void Strip(Vector3 from, Vector3 to, Vector3 side, float width, Color color, float alpha,
            float alongSharpness, float acrossSharpness, bool fadeIn = false)
        {
            var i = m_Vertices.Count;
            var h = side.normalized * (width * 0.5f);
            Add(from - h, new Vector4(0f, 0f, alongSharpness, acrossSharpness), color, fadeIn ? 0f : alpha);
            Add(from + h, new Vector4(0f, 1f, alongSharpness, acrossSharpness), color, fadeIn ? 0f : alpha);
            Add(to + h, new Vector4(1f, 1f, alongSharpness, acrossSharpness), color, alpha);
            Add(to - h, new Vector4(1f, 0f, alongSharpness, acrossSharpness), color, alpha);
            Quad(i);
        }

        void Add(Vector3 world, Vector4 uv, Color color, float alpha)
        {
            m_Vertices.Add(transform.InverseTransformPoint(world));
            m_Uvs.Add(uv);
            color.a = alpha;
            m_Colors.Add(color);
        }

        void Quad(int i)
        {
            m_Indices.Add(i); m_Indices.Add(i + 1); m_Indices.Add(i + 2);
            m_Indices.Add(i); m_Indices.Add(i + 2); m_Indices.Add(i + 3);
        }

#if UNITY_EDITOR
        public void SetEditorReferences(InspectionScanner owner, LineRenderer line, Transform origin)
        {
            scanner = owner;
            beam = line;
            beamOrigin = origin;
        }
#endif
    }
}
