using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HelmetInspection.Editor
{
    /// <summary>
    /// Replaces each defect's flat confirmation ring (which clipped into / floated over the curved shell)
    /// with a patch cut from the A2 helmet's own surface, rendered by the DefectSurfaceMarker shader.
    /// The existing halo renderer, its hidden-until-found behaviour and its green colour are unchanged,
    /// so DefectHotspot, the session and every verifier keep working. Adds the numbered-tag animator.
    /// </summary>
    public static class DefectMarkerInstaller
    {
        const string ScenePath = "Assets/HelmetInspection/Scenes/HelmetDefectInspection.unity";
        const string Root = "Assets/HelmetInspection/DefectMarkers";
        const string MeshRoot = Root + "/Generated";
        const string MaterialRoot = Root + "/Materials";
        const string PreviewRoot = Root + "/Previews";
        public const string ReportPath = Root + "/DefectMarkersReport.txt";
        const float SurfaceLift = 0.0006f;     // 0.6 mm above the shell (plus a depth offset in the shader)
        const float LineWidth = 0.002f;        // ring line width, metres

        [MenuItem("Helmet Inspection/Defect Markers/Install Surface Markers and Preview")]
        public static void InstallMenu() => Install(true);

        public static void Install(bool previews)
        {
            var log = new StringBuilder("DEFECT SURFACE MARKERS\nRun: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\n");
            try
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var helmet = GameObject.Find("A2 - DEFECTIVE SCAN");
                if (helmet == null) throw new InvalidOperationException("A2 - DEFECTIVE SCAN not found.");
                var shell = FindShell(helmet);
                var mesh = shell.sharedMesh;
                var l2w = shell.transform.localToWorldMatrix;
                var verts = mesh.vertices.Select(v => l2w.MultiplyPoint3x4(v)).ToArray();
                var srcNormals = mesh.normals;
                var normals = srcNormals.Length == verts.Length
                    ? srcNormals.Select(n => l2w.MultiplyVector(n).normalized).ToArray()
                    : new Vector3[verts.Length];
                var tris = mesh.triangles;
                log.AppendLine($"Shell: '{shell.name}' {verts.Length} verts, {tris.Length / 3} triangles.");

                Directory.CreateDirectory(MeshRoot);
                Directory.CreateDirectory(MaterialRoot);
                var markerMat = MaterialFor("M_DefectSurfaceMarker", "HelmetInspection/DefectSurfaceMarker");
                var badgeMat = MaterialFor("M_FindingBadge", "HelmetInspection/FindingBadge");
                var leaderMat = MaterialFor("M_FindingLeader", "HelmetInspection/FindingBadge");
                badgeMat.SetFloat("_Aspect", 2f);
                badgeMat.SetFloat("_Solid", 0f);
                leaderMat.SetFloat("_Solid", 1f);
                markerMat.SetFloat("_FillAlpha", 0f);   // any tint over dark red reads as brown
                leaderMat.SetColor("_BorderColor", new Color(.22f, 1f, .48f, .9f));
                EditorUtility.SetDirty(badgeMat);
                EditorUtility.SetDirty(leaderMat);

                var hotspots = helmet.GetComponentsInChildren<DefectHotspot>(true).OrderBy(h => h.DefectIndex).ToArray();
                foreach (var hotspot in hotspots)
                {
                    var data = new SerializedObject(hotspot);
                    var halo = data.FindProperty("haloRenderer").objectReferenceValue as MeshRenderer;
                    if (halo == null) throw new InvalidOperationException(hotspot.name + " has no halo renderer.");
                    var filter = halo.GetComponent<MeshFilter>();
                    var id = hotspot.name.Split(' ')[0];                  // "A2-D07"
                    var label = id.Contains("-") ? id.Substring(id.IndexOf('-') + 1) : id;   // "D07"

                    var patch = BuildPatch(hotspot, halo.transform, verts, normals, tris, false, out var ringRadius, out var patchTris);
                    if (patch == null) // scan meshes imported with reversed winding
                        patch = BuildPatch(hotspot, halo.transform, verts, normals, tris, true, out ringRadius, out patchTris);
                    if (patch == null)
                    {
                        log.AppendLine($"WARN  {id}: no exterior surface found near the defect; kept the old ring.");
                        continue;
                    }
                    patch.name = "Marker_" + id;
                    var path = $"{MeshRoot}/Marker_{id}.asset";
                    var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (existing != null)
                    {
                        EditorUtility.CopySerialized(patch, existing);
                        Object.DestroyImmediate(patch);
                        patch = existing;
                        EditorUtility.SetDirty(patch);
                    }
                    else AssetDatabase.CreateAsset(patch, path);

                    filter.sharedMesh = patch;
                    halo.sharedMaterial = markerMat;
                    halo.enabled = false;
                    halo.shadowCastingMode = ShadowCastingMode.Off;
                    halo.receiveShadows = false;
                    halo.lightProbeUsage = LightProbeUsage.Off;
                    halo.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    halo.allowOcclusionWhenDynamic = false;
                    GameObjectUtility.SetStaticEditorFlags(halo.gameObject, 0);
                    var animator = halo.GetComponent<DefectMarkerAnimator>() ?? halo.gameObject.AddComponent<DefectMarkerAnimator>();
                    animator.SetEditorReferences(halo, hotspot, badgeMat, leaderMat, label);
                    EditorUtility.SetDirty(halo);
                    EditorUtility.SetDirty(filter);
                    EditorUtility.SetDirty(animator);
                    log.AppendLine($"PASS  {id} ({(hotspot.IsHole ? "hole" : "surface")}): ring {ringRadius * 1000f:F1} mm radius, " +
                                   $"{patchTris} surface triangles, tag '{label}'.");
                }
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");
                log.AppendLine($"Installed {hotspots.Length} surface markers. Halo renderers start hidden; scan logic unchanged.");
                if (previews) CapturePreviews(log);
                log.AppendLine("RESULT: PASS");
                Debug.Log("[Defect Markers] PASS\n" + log);
            }
            catch (Exception e)
            {
                log.AppendLine("RESULT: FAIL - " + e);
                Debug.LogError("[Defect Markers] FAIL: " + e);
                throw;
            }
            finally
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(ReportPath, log.ToString());
            }
        }

        static MeshFilter FindShell(GameObject helmet)
        {
            var filters = helmet.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f.sharedMesh != null && f.GetComponentInParent<DefectHotspot>() == null).ToArray();
            var shell = filters.FirstOrDefault(f => f.name == "Shell Scan Mesh") ??
                        filters.OrderByDescending(f => f.sharedMesh.vertexCount).FirstOrDefault();
            if (shell == null) throw new InvalidOperationException("A2 shell mesh not found.");
            return shell;
        }

        static Material MaterialFor(string name, string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) throw new InvalidOperationException("Shader not found: " + shaderName);
            var path = $"{MaterialRoot}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Cuts the exterior shell triangles around a defect, lifted slightly off the surface,
        /// with UVs in the defect's tangent plane (ring at radius 1).</summary>
        static Mesh BuildPatch(DefectHotspot hotspot, Transform halo, Vector3[] verts, Vector3[] normals, int[] tris,
            bool reversedWinding, out float ringRadius, out int patchTris)
        {
            var center = hotspot.MeasuredCenter;
            var n = hotspot.ScannerNormal.normalized;
            ringRadius = hotspot.MarkerRadius * (hotspot.IsHole ? 0.68f : 0.52f) + 0.002f;
            var extent = ringRadius * 1.75f + 0.003f;
            var extent2 = extent * extent;
            var t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var b = Vector3.Cross(n, t);

            var map = new Dictionary<int, int>();
            var outV = new List<Vector3>();
            var outUv = new List<Vector2>();
            var outUv1 = new List<Vector2>();
            var outT = new List<int>();
            var width = LineWidth / ringRadius;
            for (var i = 0; i < tris.Length; i += 3)
            {
                int a = tris[i], c = tris[i + 1], d = tris[i + 2];
                var pa = verts[a]; var pc = verts[c]; var pd = verts[d];
                if ((pa - center).sqrMagnitude > extent2 && (pc - center).sqrMagnitude > extent2 && (pd - center).sqrMagnitude > extent2)
                    continue;
                var faceN = Vector3.Cross(pc - pa, pd - pa) * (reversedWinding ? -1f : 1f);
                if (faceN.sqrMagnitude < 1e-14f) continue;
                // Unity winding: front-face normal is cross(b-a, c-a) in left-handed space.
                // exterior-facing only; steep dent walls are kept, the inner shell (facing away) is not
                if (Vector3.Dot(faceN.normalized, n) < -0.25f) continue;
                // planar distance keeps the patch to this side of the shell
                if (Mathf.Abs(Vector3.Dot((pa + pc + pd) / 3f - center, n)) > extent * 0.8f) continue;
                foreach (var idx in reversedWinding ? new[] { a, d, c } : new[] { a, c, d })
                {
                    if (!map.TryGetValue(idx, out var ni))
                    {
                        ni = outV.Count;
                        map[idx] = ni;
                        var vn = normals[idx];
                        if (vn.sqrMagnitude < 0.5f) vn = n;
                        if (Vector3.Dot(vn, n) < 0f) vn = -vn;
                        var p = verts[idx] + vn * SurfaceLift;
                        outV.Add(halo.InverseTransformPoint(p));
                        var rel = verts[idx] - center;
                        outUv.Add(new Vector2(Vector3.Dot(rel, t), Vector3.Dot(rel, b)) / ringRadius);
                        outUv1.Add(new Vector2(width, 0f));
                    }
                    outT.Add(ni);
                }
            }
            patchTris = outT.Count / 3;
            if (patchTris == 0) return null;
            var m = new Mesh();
            if (outV.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(outV);
            m.SetUVs(0, outUv);
            m.SetUVs(1, outUv1);
            m.SetTriangles(outT, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ previews

        static readonly (string name, Vector3 pos, float fov)[] Views =
        {
            ("Markers_Front", new Vector3(0.45f, 1.22f, 0.17f), 42f),
            ("Markers_Left", new Vector3(0.02f, 1.24f, 0.58f), 42f),
            ("Markers_Right", new Vector3(0.88f, 1.22f, 0.64f), 42f),
            ("Markers_Back", new Vector3(0.45f, 1.26f, 1.03f), 42f),
            ("Markers_Top", new Vector3(0.47f, 1.52f, 0.55f), 42f),
            ("Markers_Trainee", new Vector3(0.1f, 1.62f, -0.35f), 55f),
        };

        static void CapturePreviews(StringBuilder log)
        {
            Directory.CreateDirectory(PreviewRoot);
            var helmet = GameObject.Find("A2 - DEFECTIVE SCAN");
            var target = helmet.transform.position + Vector3.up * 0.02f;
            var hotspots = helmet.GetComponentsInChildren<DefectHotspot>(true);
            var green = new Color(0.22f, 1f, 0.48f, 0.92f);
            var block = new MaterialPropertyBlock();
            var animators = new List<DefectMarkerAnimator>();
            foreach (var h in hotspots)
            {
                var halo = new SerializedObject(h).FindProperty("haloRenderer").objectReferenceValue as Renderer;
                if (halo == null) continue;
                halo.enabled = true;
                halo.GetPropertyBlock(block);
                block.SetColor("_BaseColor", green);
                block.SetFloat("_RevealStart", -100f);
                halo.SetPropertyBlock(block);
                var animator = halo.GetComponent<DefectMarkerAnimator>();
                if (animator != null) animators.Add(animator);
            }
            try
            {
                foreach (var v in Views)
                {
                    var cam = new GameObject("Marker preview camera").AddComponent<Camera>();
                    cam.transform.position = v.pos;
                    cam.transform.LookAt(v.name == "Markers_Trainee" ? target : target);
                    cam.fieldOfView = v.fov;
                    cam.nearClipPlane = 0.02f;
                    foreach (var a in animators) a.ShowTagForPreview(cam);
                    Render(cam, $"{PreviewRoot}/{v.name}.png");
                    foreach (var a in animators) a.DestroyPreviewTag();
                    Object.DestroyImmediate(cam.gameObject);
                }
            }
            finally
            {
                // discard the temporary "all found" state
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            log.AppendLine($"Previews: {Views.Length} images in {PreviewRoot} (all markers shown as found).");
        }

        static void Render(Camera camera, string path)
        {
            var target = new RenderTexture(1280, 960, 24) { antiAliasing = 4 };
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
        }
    }
}
