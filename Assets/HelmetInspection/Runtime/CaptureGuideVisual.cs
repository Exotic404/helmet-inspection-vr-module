using System.Collections.Generic;
using UnityEngine;

namespace HelmetInspection
{
    /// <summary>
    /// Presentation only, for capture practice: shows the areas already captured as soft green dots on
    /// the helmet, the starting area as an amber dot, and a ring at the aim point that is green inside
    /// the distance band, amber outside it and fills while a hold (recover / close loop) builds up.
    /// Without it the learner had to guess where "an area you already captured" was.
    /// Draws with the scanner laser's own shader; no colliders or physics.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class CaptureGuideVisual : MonoBehaviour
    {
        static readonly Color Captured = new Color(.30f, 1f, .45f), Start = new Color(1f, .68f, .12f),
            Good = new Color(.30f, 1f, .45f), Off = new Color(1f, .62f, .10f);

        TrainingSessionController lesson;
        Mesh mesh;
        readonly List<Vector3> vertices = new List<Vector3>(256);
        readonly List<Vector4> uvs = new List<Vector4>(256);
        readonly List<Color> colours = new List<Color>(256);
        readonly List<int> indices = new List<int>(384);

        public static void Ensure(TrainingSessionController owner)
        {
            if (owner == null) return;
            var existing = owner.GetComponentInChildren<CaptureGuideVisual>(true);
            if (existing != null) return;
            var laser = FindAnyObjectByType<ScannerLaserVisual>(FindObjectsInactive.Include);
            var source = laser != null ? laser.GetComponent<MeshRenderer>().sharedMaterial : null;
            if (source == null) return;
            var go = new GameObject("Capture practice guide");
            go.transform.SetParent(owner.transform, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var guide = go.AddComponent<CaptureGuideVisual>();
            guide.lesson = owner;
            var material = new Material(source) { name = "Capture guide (laser)" };
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        void Awake()
        {
            mesh = new Mesh { name = "Capture guide", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            var renderer = GetComponent<MeshRenderer>();
            if (renderer != null && renderer.sharedMaterial != null) Destroy(renderer.sharedMaterial);
        }

        void LateUpdate()
        {
            vertices.Clear(); uvs.Clear(); colours.Clear(); indices.Clear();
            var view = Camera.main != null ? Camera.main.transform : null;
            if (lesson != null && view != null && lesson.CapturePracticeActive && lesson.CaptureHelmet != null)
                Build(view);
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.localScale = Vector3.one;
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colours);
            mesh.SetTriangles(indices, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
        }

        void Build(Transform view)
        {
            var helmet = lesson.CaptureHelmet;
            var samples = lesson.CaptureSamplesLocal;
            int stage = lesson.CaptureStage;
            float pulse = .75f + .25f * Mathf.Sin(Time.unscaledTime * 6f);
            for (int i = 0; i < samples.Count; i++)
            {
                var world = helmet.TransformPoint(samples[i]);
                if (i == 0)
                {
                    // the start area: amber, and pulsing while it is the goal
                    float size = stage == 4 ? .026f : .016f;
                    Blob(view, world, size, Start, stage == 4 ? 1.3f * pulse : .8f);
                }
                else Blob(view, world, .011f, Captured, stage == 3 ? .9f * pulse : .6f);
            }
            var aim = lesson.CaptureAimState;
            if (aim == TrainingSessionController.CaptureAim.None || stage == 2) return;
            var colour = aim == TrainingSessionController.CaptureAim.Good ? Good : Off;
            var hold = lesson.CaptureHoldProgress;
            Ring(view, lesson.CaptureAimPoint, .016f, colour, .9f);
            if (hold > 0f) Blob(view, lesson.CaptureAimPoint, .006f + .014f * hold, colour, .6f + .8f * hold);
        }

        void Blob(Transform view, Vector3 world, float radius, Color colour, float alpha)
        {
            var toEye = (view.position - world).normalized;
            var centre = world + toEye * .003f;   // just in front of the shell, never inside it
            var right = Vector3.Cross(toEye, view.up).normalized * radius;
            var up = Vector3.Cross(right.normalized, toEye) * radius;
            int i = vertices.Count;
            Add(centre - right - up, new Vector4(0, 0, 4, 4), colour, alpha);
            Add(centre - right + up, new Vector4(0, 1, 4, 4), colour, alpha);
            Add(centre + right + up, new Vector4(1, 1, 4, 4), colour, alpha);
            Add(centre + right - up, new Vector4(1, 0, 4, 4), colour, alpha);
            Quad(i);
        }

        void Ring(Transform view, Vector3 world, float radius, Color colour, float alpha)
        {
            var toEye = (view.position - world).normalized;
            var centre = world + toEye * .003f;
            var right = Vector3.Cross(toEye, view.up).normalized;
            var up = Vector3.Cross(right, toEye);
            const int segments = 20;
            float width = radius * .22f;
            for (int s = 0; s < segments; s++)
            {
                float a0 = s * Mathf.PI * 2f / segments, a1 = (s + 1) * Mathf.PI * 2f / segments;
                var p0 = centre + (right * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * radius;
                var p1 = centre + (right * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * radius;
                var side = (p0 + p1) * .5f - centre;
                side = side.normalized * (width * .5f);
                int i = vertices.Count;
                Add(p0 - side, new Vector4(0, 0, 0, 6), colour, alpha);
                Add(p0 + side, new Vector4(0, 1, 0, 6), colour, alpha);
                Add(p1 + side, new Vector4(1, 1, 0, 6), colour, alpha);
                Add(p1 - side, new Vector4(1, 0, 0, 6), colour, alpha);
                Quad(i);
            }
        }

        void Add(Vector3 world, Vector4 uv, Color colour, float alpha)
        {
            vertices.Add(world); uvs.Add(uv); colour.a = alpha; colours.Add(colour);
        }

        void Quad(int i)
        {
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
        }
    }
}
