using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HelmetInspection.Editor
{
    /// <summary>
    /// Display and scanner pass (Dec 2026), presentation only.
    /// 1. The two instruction displays and the module header lose their flat, unlit UI colour plates;
    ///    the workshop now models them as lit, textured housings / a printed sign (build_workshop.py +
    ///    make_panels.py) and the live TextMeshPro text is restyled in the training-centre banner's
    ///    lettering (DejaVu Sans Condensed Bold, white / grey / safety-yellow).
    /// 2. INS-01 is re-modelled as a handheld stereo laser scanner (Tools/ScannerArt/build_scanner.py)
    ///    under the existing scanner root: same grab, socket, beam origin, collider and scripts.
    /// 3. The single cyan line is replaced by a cross-laser visual (ScannerLaserVisual).
    /// Gameplay colliders, defect data, hotspots and interaction components are not touched.
    /// </summary>
    public static class ScannerAndDisplayPass
    {
        const string ScenePath = WorkshopArtPass.ScenePath;
        const string ArtRoot = ArtRefreshInstaller.Root;
        const string ScannerSource = ArtRoot + "/Source/HandheldScanner.mesh.json";
        const string ScannerVisualName = "VISUAL - Precision Inspector";
        const string TextureRoot = "Assets/HelmetInspection/WorkshopArt/Textures";
        const string FontRoot = "Assets/HelmetInspection/Fonts";
        const string FontFile = FontRoot + "/DejaVuSansCondensed-Bold.ttf";
        const string FontAssetPath = FontRoot + "/UPRAISE Condensed Bold SDF.asset";
        const string LiberationPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        const string LaserMaterialPath = "Assets/HelmetInspection/Materials/M_ScannerLaser.mat";
        const string ReviewRoot = "Builds/Review";
        public const string LaserObjectName = "Laser Projection";

        static readonly Color White = new Color(.94f, .94f, .92f);
        static readonly Color Amber = new Color(.94f, .70f, .08f);
        static readonly Color Body = new Color(.86f, .88f, .89f);
        static readonly Color Muted = new Color(.62f, .66f, .68f);
        static readonly Color LaserBlue = new Color(.30f, .62f, 1f);

        [Serializable] class Source { public int version; public string coordinateSystem; public float[] projector; public MeshData[] meshes; }
        [Serializable] class MeshData { public string name; public string material; public float[] positions; public float[] normals; public float[] uv; public int[] triangles; }

        [MenuItem("Helmet Inspection/Workshop Art Pass/Restyle Displays and Scanner")]
        public static void RunMenu()
        {
            var log = new StringBuilder();
            Run(log);
            Debug.Log("[Display + Scanner pass]\n" + log);
        }

        public static void Run(StringBuilder log)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var font = CondensedFont(log);
            RestyleDisplays(font, log);
            DressScanner(log);
            InstallLaser(log);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ lettering

        static TMP_FontAsset CondensedFont(StringBuilder log)
        {
            const string chars = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~°·–—’…×";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (existing != null && existing.characterTable.Count >= 95 && existing.atlasTexture != null &&
                existing.atlasTexture.width > 1)
                return existing;
            if (existing != null) AssetDatabase.DeleteAsset(FontAssetPath);
            AssetDatabase.ImportAsset(FontFile, ImportAssetOptions.ForceSynchronousImport);
            var source = AssetDatabase.LoadAssetAtPath<Font>(FontFile);
            if (source == null) throw new FileNotFoundException("Missing font", FontFile);
            var asset = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, false);
            asset.name = "UPRAISE Condensed Bold SDF";
            AssetDatabase.CreateAsset(asset, FontAssetPath);
            var atlas = asset.atlasTexture;
            atlas.name = asset.name + " Atlas";
            AssetDatabase.AddObjectToAsset(atlas, asset);
            var fallback = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(LiberationPath);
            if (fallback != null && fallback.material != null) asset.material.shader = fallback.material.shader;
            asset.material.name = asset.name + " Material";
            AssetDatabase.AddObjectToAsset(asset.material, asset);
            asset.TryAddCharacters(chars, out var missing);
            atlas = asset.atlasTexture;
            asset.atlasPopulationMode = AtlasPopulationMode.Static;
            if (fallback != null) asset.fallbackFontAssetTable = new List<TMP_FontAsset> { fallback };
            EditorUtility.SetDirty(atlas);
            EditorUtility.SetDirty(asset.material);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(FontAssetPath, ImportAssetOptions.ForceSynchronousImport);
            asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            log.AppendLine($"Font: {asset.name}, {asset.characterTable.Count} glyphs in a {asset.atlasTexture.width}px static atlas" +
                           (string.IsNullOrEmpty(missing) ? "" : $" (missing: {missing})") + ".");
            return asset;
        }

        static void RestyleDisplays(TMP_FontAsset font, StringBuilder log)
        {
            var images = Object.FindObjectsByType<Image>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int hidden = 0;
            foreach (var image in images)
            {
                if (image.name is "Header Navy Plate" or "Intro Plate" or "Findings Plate")
                {
                    image.enabled = false; // the lit, textured wall art behind the canvas replaces it
                    EditorUtility.SetDirty(image);
                    hidden++;
                }
                else if (image.name == "Completion Panel")
                {
                    image.color = new Color(.07f, .40f, .21f, .97f);
                    EditorUtility.SetDirty(image);
                }
            }
            if (hidden != 3) throw new InvalidOperationException($"Expected 3 UI plates, found {hidden}.");

            var texts = Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            TMP_Text T(string name) => texts.SingleOrDefault(t => t.name == name) ??
                                       throw new InvalidOperationException("Missing text " + name);

            void Style(TMP_Text t, TMP_FontAsset f, Color c, float size)
            {
                if (f != null)
                {
                    t.font = f;
                    t.fontSharedMaterial = f.material;
                }
                t.color = c;
                t.fontSize = size;
                t.fontStyle = FontStyles.Normal;
                t.outlineWidth = 0f;
                t.raycastTarget = false;
                EditorUtility.SetDirty(t);
            }

            // Module header: lettering of the UPRAISE banner above it (bold white lead, smaller grey rest),
            // starting right of the printed orange accent bar.
            var header = T("Objective");
            Style(header, font, White, 80f);
            header.enableAutoSizing = true;
            header.fontSizeMin = 40f;
            header.fontSizeMax = 84f;
            header.characterSpacing = 1.5f;
            header.alignment = TextAlignmentOptions.MidlineLeft;
            header.richText = true;
            var hr = header.rectTransform;
            hr.sizeDelta = new Vector2(1700f, 170f);
            hr.anchoredPosition = new Vector2(2f, 12f);
            header.text = "MODULE 1  <size=74%><color=#C8CCCE>/  HELMET DEFECT INSPECTION</color></size>";

            // Display header rows (eyebrow / findings count) sit level with the orange bar of the band.
            foreach (var name in new[] { "Intro Eyebrow", "Progress" })
            {
                var t = T(name);
                Style(t, font, Amber, name == "Progress" ? 46f : 40f);
                t.characterSpacing = 2f;
                var r = t.rectTransform;
                r.anchoredPosition = new Vector2(r.anchoredPosition.x, 368f);
            }
            Style(T("Intro Title"), font, White, 64f);
            Style(T("Completion Text"), font, White, 44f);
            foreach (var name in new[] { "Intro Body", "Defect Detail" }) Style(T(name), null, Body, T(name).fontSize);
            foreach (var name in new[] { "Comfort Hint", "Data Provenance" }) Style(T(name), null, Muted, T(name).fontSize);
            log.AppendLine("Displays: 3 flat UI plates hidden (lit wall art replaces them); header, eyebrow, findings and titles " +
                           "set in UPRAISE Condensed Bold to match the training-centre banner.");
        }

        // ------------------------------------------------------------------ scanner model

        static void DressScanner(StringBuilder log)
        {
            var scanner = Object.FindFirstObjectByType<InspectionScanner>(FindObjectsInactive.Include)
                          ?? throw new InvalidOperationException("Scanner is missing.");
            var visual = scanner.transform.Find(ScannerVisualName)
                         ?? throw new InvalidOperationException("Scanner visual root is missing.");
            for (var i = visual.childCount - 1; i >= 0; --i) Object.DestroyImmediate(visual.GetChild(i).gameObject);

            var src = JsonUtility.FromJson<Source>(File.ReadAllText(ScannerSource));
            if (src.version != 1 || src.coordinateSystem != "UnityLeftHandedYUp")
                throw new InvalidOperationException("Unsupported scanner export.");
            var materials = new Dictionary<string, Material>
            {
                ["Shell"] = Lit("Shell", "Paint", new Color(.30f, .31f, .33f), 0f, .5f, true),
                ["Rubber"] = Lit("Rubber", "Rubber", new Color(.42f, .43f, .44f), 0f, .45f, true),
                ["Metal"] = Lit("Metal", "Brushed", new Color(.78f, .79f, .80f), .85f, .6f, true),
                ["Accent"] = Lit("Accent", "Paint", new Color(.92f, .30f, .05f), 0f, .55f, true),
                ["Glass"] = Lit("Glass", null, new Color(.015f, .017f, .02f), 0f, .9f, false),
                ["Emitter"] = Lit("LaserEmitter", null, new Color(.10f, .26f, .62f), 0f, .7f, false, LaserBlue * 1.6f),
                ["Display"] = Lit("Display", "Panels", Color.white, 0f, .75f, false, Color.white * 1.2f, emissionMap: true),
                ["Badge"] = Lit("Badge", "Panels", Color.white, 0f, .35f, false),
            };
            Renderer emitter = null;
            var triangles = 0;
            foreach (var d in src.meshes)
            {
                var path = ArtRoot + "/Generated/Meshes/InspectorScanner_Handheld_" + d.material + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null)
                {
                    mesh = new Mesh();
                    AssetDatabase.CreateAsset(mesh, path);
                }
                mesh.Clear();
                mesh.name = "InspectorScanner_Handheld_" + d.material;
                var n = d.positions.Length / 3;
                mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = Enumerable.Range(0, n).Select(i => new Vector3(d.positions[i * 3], d.positions[i * 3 + 1], d.positions[i * 3 + 2])).ToArray();
                mesh.normals = Enumerable.Range(0, n).Select(i => new Vector3(d.normals[i * 3], d.normals[i * 3 + 1], d.normals[i * 3 + 2])).ToArray();
                mesh.uv = Enumerable.Range(0, n).Select(i => new Vector2(d.uv[i * 2], d.uv[i * 2 + 1])).ToArray();
                mesh.triangles = d.triangles;
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                EditorUtility.SetDirty(mesh);
                triangles += d.triangles.Length / 3;

                var go = new GameObject(d.name);
                go.transform.SetParent(visual, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = materials[d.material];
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                r.shadowCastingMode = d.material is "Display" or "Badge" or "Emitter" ? ShadowCastingMode.Off : ShadowCastingMode.On;
                if (d.material == "Emitter") emitter = r;
            }
            if (emitter == null) throw new InvalidOperationException("Scanner export has no emitter mesh.");

            var so = new SerializedObject(scanner);
            so.FindProperty("emitterRenderer").objectReferenceValue = emitter;
            so.FindProperty("emitterColor").colorValue = LaserBlue;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Refit the existing hull (same component, same pivot) to the new silhouette.
            var hull = scanner.GetComponent<BoxCollider>() ?? throw new InvalidOperationException("Scanner hull missing.");
            var bounds = new Bounds();
            var first = true;
            foreach (var f in visual.GetComponentsInChildren<MeshFilter>())
            foreach (var v in f.sharedMesh.vertices)
            {
                var p = hull.transform.InverseTransformPoint(f.transform.TransformPoint(v));
                if (first) { bounds = new Bounds(p, Vector3.zero); first = false; }
                else bounds.Encapsulate(p);
            }
            hull.center = bounds.center;
            hull.size = bounds.size + Vector3.one * .002f;
            EditorUtility.SetDirty(hull);
            AssetDatabase.SaveAssets();
            log.AppendLine($"Scanner: handheld stereo laser scanner, {src.meshes.Length} meshes / {triangles} triangles; hull refit to " +
                           $"{hull.size.x * 100f:F1} x {hull.size.y * 100f:F1} x {hull.size.z * 100f:F1} cm.");
        }

        static Material Lit(string name, string textureSet, Color color, float metallic, float smoothness, bool mask,
            Color? emission = null, bool emissionMap = false)
        {
            var path = ArtRoot + "/Generated/Materials/InspectorScanner_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.name = "InspectorScanner_" + name;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            m.SetTexture("_BaseMap", null);
            m.SetTexture("_BumpMap", null);
            m.SetTexture("_MetallicGlossMap", null);
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_METALLICSPECGLOSSMAP");
            if (textureSet != null)
            {
                m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureRoot}/T_WS_{textureSet}_Albedo.png"));
                var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureRoot}/T_WS_{textureSet}_Normal.png");
                if (normal != null)
                {
                    m.SetTexture("_BumpMap", normal);
                    m.SetFloat("_BumpScale", .6f);
                    m.EnableKeyword("_NORMALMAP");
                }
                var maskTex = mask ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureRoot}/T_WS_{textureSet}_Mask.png") : null;
                if (maskTex != null)
                {
                    m.SetTexture("_MetallicGlossMap", maskTex);
                    m.EnableKeyword("_METALLICSPECGLOSSMAP");
                    m.SetFloat("_SmoothnessTextureChannel", 0f);
                }
            }
            if (emission.HasValue && emission.Value.maxColorComponent > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.SetTexture("_EmissionMap", emissionMap
                    ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureRoot}/T_WS_{textureSet}_Emission.png")
                    : null);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ laser

        static void InstallLaser(StringBuilder log)
        {
            var scanner = Object.FindFirstObjectByType<InspectionScanner>(FindObjectsInactive.Include);
            var so = new SerializedObject(scanner);
            var line = (LineRenderer)so.FindProperty("beam").objectReferenceValue ??
                       throw new InvalidOperationException("Scanner beam LineRenderer is missing.");
            var origin = (Transform)so.FindProperty("beamOrigin").objectReferenceValue ??
                         throw new InvalidOperationException("Scanner beam origin is missing.");

            var shader = Shader.Find("HelmetInspection/Scanner Laser") ??
                         throw new InvalidOperationException("Scanner Laser shader did not compile.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(LaserMaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, LaserMaterialPath);
            }
            material.shader = shader;
            material.SetColor("_Color", Color.white);
            material.SetFloat("_Intensity", 2.2f);
            material.SetFloat("_Sharpness", 8f);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);

            // The scanner keeps driving its LineRenderer end point (aim + acquisition); it is no longer drawn.
            line.enabled = false;
            line.sharedMaterial = material;
            EditorUtility.SetDirty(line);

            var t = scanner.transform.Find(LaserObjectName);
            if (t == null)
            {
                t = new GameObject(LaserObjectName, typeof(MeshFilter), typeof(MeshRenderer), typeof(ScannerLaserVisual)).transform;
                t.SetParent(scanner.transform, false);
            }
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
            var r = t.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            t.GetComponent<MeshFilter>().sharedMesh = null;
            var visual = t.GetComponent<ScannerLaserVisual>();
            visual.SetEditorReferences(scanner, line, origin);
            EditorUtility.SetDirty(visual);
            log.AppendLine("Laser: cross-laser sheets, projected laser cross, aim glow and scan sweep (ScannerLaserVisual); " +
                           "the original LineRenderer still carries the beam end point but is hidden.");
        }

        // ------------------------------------------------------------------ review images (not saved into the scene)

        public static void RenderReview(StringBuilder log)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Directory.CreateDirectory(ReviewRoot);
            Capture("BackWall", new Vector3(.15f, 1.72f, -.55f), new Vector3(.15f, 1.98f, 2.4f), 60f);
            Capture("Displays_Left", new Vector3(-.75f, 1.62f, .9f), new Vector3(-1.0f, 1.6f, 2.4f), 55f);
            Capture("Clock", new Vector3(-1.35f, 2.3f, 1.55f), new Vector3(-1.45f, 2.42f, 2.4f), 32f);
            Capture("LeftWall_ToolChest", new Vector3(-.4f, 1.55f, -.6f), new Vector3(-2.3f, .9f, .75f), 62f);

            var scanner = Object.FindFirstObjectByType<InspectionScanner>(FindObjectsInactive.Include);
            var so = new SerializedObject(scanner);
            var line = (LineRenderer)so.FindProperty("beam").objectReferenceValue;
            var origin = (Transform)so.FindProperty("beamOrigin").objectReferenceValue;
            var laser = scanner.transform.Find(LaserObjectName).GetComponent<ScannerLaserVisual>();
            var body = scanner.GetComponent<Rigidbody>();
            var target = Object.FindObjectsByType<DefectHotspot>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(h => !h.IsHole).OrderBy(h => h.DefectIndex).FirstOrDefault();
            if (target != null)
            {
                var normal = target.MarkerNormal.normalized;
                var tip = target.MeasuredCenter + normal * .26f + Vector3.up * .03f;
                var forward = (target.MeasuredCenter - tip).normalized;
                var rotation = Quaternion.LookRotation(forward, Vector3.up);
                // place the root so that the beam origin lands on 'tip'
                var local = scanner.transform.InverseTransformPoint(origin.position);
                scanner.transform.SetPositionAndRotation(tip - rotation * local, rotation);
                Physics.SyncTransforms();
                var end = target.MeasuredCenter;
                if (Physics.Raycast(origin.position, origin.forward, out var hit, .6f, ~0, QueryTriggerInteraction.Ignore) &&
                    !hit.collider.transform.IsChildOf(scanner.transform))
                    end = hit.point;
                line.positionCount = 2;
                line.SetPosition(0, origin.position);
                line.SetPosition(1, end);
                laser.RebuildNow();
                var side = Vector3.Cross(Vector3.up, forward).normalized;
                Capture("Scanner_Aim", tip - forward * .30f + side * .16f + Vector3.up * .10f, (tip + end) * .5f, 50f);
                Capture("Scanner_Close", tip - forward * .10f - side * .17f + Vector3.up * .07f, tip - forward * .05f - Vector3.up * .03f, 45f);
                Capture("Laser_Surface", end + normal * .16f - side * .06f + Vector3.up * .05f, end, 40f);
            }
            log.AppendLine($"Review images: {ReviewRoot}/*.png");
            // discard the temporary pose and mesh
            EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
        }

        static void Capture(string name, Vector3 position, Vector3 lookAt, float fov)
        {
            var camera = new GameObject("Review camera").AddComponent<Camera>();
            camera.transform.position = position;
            camera.transform.LookAt(lookAt);
            camera.fieldOfView = fov;
            camera.nearClipPlane = .01f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            var target = new RenderTexture(1280, 960, 24) { antiAliasing = 4 };
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0);
            image.Apply();
            File.WriteAllBytes($"{ReviewRoot}/{name}.png", image.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(camera.gameObject);
        }
    }
}
