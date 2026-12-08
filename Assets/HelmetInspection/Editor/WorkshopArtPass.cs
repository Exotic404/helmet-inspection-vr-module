using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace HelmetInspection.Editor
{
    /// <summary>
    /// Workshop art pass (Dec 2026): replaces the Metrology Studio presentation with a modelled,
    /// textured workshop and a fully baked lighting setup tuned for Quest 3.
    /// Presentation only: adds no colliders and leaves helmets, defect data, scanner, XR rig,
    /// interactions, UI canvases and narration untouched.
    /// Source: Tools/WorkshopArt/*.py (Blender 5 + numpy) -> ArtSource/Workshop/Export/*.mesh.json.
    /// </summary>
    public static class WorkshopArtPass
    {
        public const string ScenePath = "Assets/HelmetInspection/Scenes/HelmetDefectInspection.unity";
        public const string ArtRootName = "ART - Workshop Bay";
        public const string OldArtRootName = "ART - Metrology Studio";
        const string KeptGroupName = "Kept From Metrology Studio";
        const string AssetRoot = "Assets/HelmetInspection/WorkshopArt";
        const string TextureRoot = AssetRoot + "/Textures";
        const string MaterialRoot = AssetRoot + "/Materials";
        const string MeshRoot = AssetRoot + "/Meshes";
        const string SourceRoot = "ArtSource/Workshop/Export";
        const string PreviewRoot = AssetRoot + "/Previews";
        const string TriggerFile = AssetRoot + "/RUN_WORKSHOP_ART_PASS.txt";
        public const string ReportPath = AssetRoot + "/WorkshopArtPassReport.txt";

        // One movable item per file (build_workshop.py): vertices relative to its pivot, one submesh per material.
        [Serializable]
        class MeshSource
        {
            public string name;
            public string group;
            public string item;
            public string itemName;     // WS_<Group>_<Item>; equals name for single-part items
            public string part;         // empty for single-part items
            public float[] itemPivot;
            public float[] pivot;
            public bool castShadows = true;
            public bool detail;
            public bool collider;
            public float lightmapScale = 1f;
            public float[] positions;
            public float[] normals;
            public float[] uv;
            public Submesh[] submeshes;
        }

        [Serializable]
        class Submesh
        {
            public string material;
            public int[] triangles;
        }

        struct MatSpec
        {
            public string tex;          // texture set name (T_WS_<tex>_*) or null
            public Color color;
            public float metallic;
            public float smoothness;    // scale when a mask is used, absolute otherwise
            public bool mask;
            public float normalScale;
            public Color emission;      // black = none
            public bool emissionMap;
        }

        static MatSpec M(string tex, Color c, float metal, float smooth, bool mask = true, float normal = 1f) =>
            new MatSpec { tex = tex, color = c, metallic = metal, smoothness = smooth, mask = mask, normalScale = normal, emission = Color.black };

        static readonly Dictionary<string, MatSpec> Specs = new Dictionary<string, MatSpec>
        {
            ["Concrete"] = M("Concrete", new Color(1f, 1f, 1f), 0f, .75f, true, 1f),
            ["BlockWall"] = M("BlockWall", new Color(1f, 1f, 1f), 0f, .8f, true, 1f),
            ["PaintGraphite"] = M("Paint", new Color(.16f, .17f, .18f), 0f, .55f),
            ["PaintLight"] = M("Paint", new Color(.70f, .71f, .70f), 0f, .55f),
            ["PaintOrange"] = M("Paint", new Color(.92f, .30f, .05f), 0f, .55f),
            ["PaintYellow"] = M("Paint", new Color(.93f, .65f, .05f), 0f, .55f),
            ["PaintRed"] = M("Paint", new Color(.65f, .06f, .05f), 0f, .60f),
            ["Cardboard"] = M("Paint", new Color(.56f, .42f, .27f), 0f, .30f),
            ["Brushed"] = M("Brushed", new Color(.80f, .81f, .82f), .85f, .6f),
            ["Rubber"] = M("Rubber", new Color(1f, 1f, 1f), 0f, .8f, true, 1f),
            ["Wood"] = M("Wood", new Color(1f, 1f, 1f), 0f, .7f),
            ["Pegboard"] = M("Pegboard", new Color(1f, 1f, 1f), 0f, .8f),
            ["Hazard"] = M("Hazard", new Color(1f, 1f, 1f), 0f, .8f),
            ["Corrugated"] = M("Corrugated", new Color(.70f, .71f, .72f), 0f, .6f),
            ["Emissive"] = new MatSpec { color = new Color(1f, .97f, .92f), smoothness = .3f, emission = new Color(1f, .96f, .88f) * 2.2f, normalScale = 1f },
            ["Signs"] = new MatSpec { tex = "Signs", color = Color.white, smoothness = .3f, normalScale = 1f, emission = Color.black },
            ["SignsLit"] = new MatSpec { tex = "Signs", color = Color.white, smoothness = .4f, normalScale = 1f, emission = Color.white * 1.3f, emissionMap = true },
            ["Panels"] = new MatSpec { tex = "Panels", color = Color.white, smoothness = .35f, normalScale = 1f, emission = Color.black },
            ["PanelsLit"] = new MatSpec { tex = "Panels", color = Color.white, smoothness = .45f, normalScale = 1f, emission = Color.white * .9f, emissionMap = true },
            ["GlossBlack"] = M(null, new Color(.03f, .03f, .035f), 0f, .5f, false),
            ["ShellWhite"] = M(null, new Color(.85f, .85f, .83f), 0f, .45f, false),
            ["ShellBlue"] = M(null, new Color(.08f, .22f, .50f), 0f, .45f, false),
        };

        // ------------------------------------------------------------------ menu entry points

        [MenuItem("Helmet Inspection/Workshop Art Pass/Install, Bake and Preview")]
        public static void InstallBakeAndPreviewMenu() => Run(bake: true, previews: true);

        [MenuItem("Helmet Inspection/Workshop Art Pass/Install Only (no bake)")]
        public static void InstallOnlyMenu() => Run(bake: false, previews: true);

        [MenuItem("Helmet Inspection/Workshop Art Pass/Bake Lighting Only")]
        public static void BakeOnlyMenu()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var log = new StringBuilder();
            Bake(log);
            CapturePreviews(log);
            File.AppendAllText(ReportPath, log.ToString());
        }

        /// <summary>Batch-mode entry: -executeMethod HelmetInspection.Editor.WorkshopArtPass.RunBatch</summary>
        public static void RunBatch() => Run(bake: true, previews: true);

        public static void Run(bool bake, bool previews)
        {
            var log = new StringBuilder();
            var sw = Stopwatch.StartNew();
            try
            {
                log.AppendLine("HELMET INSPECTION MODULE 1 - WORKSHOP ART PASS");
                log.AppendLine("Run: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                Install(log);
                if (bake) Bake(log);
                if (previews) CapturePreviews(log);
                log.AppendLine($"RESULT: PASS in {sw.Elapsed.TotalSeconds:F0} s");
                Debug.Log("[Workshop Art Pass] PASS\n" + log);
            }
            catch (Exception e)
            {
                log.AppendLine("RESULT: FAIL - " + e);
                Debug.LogError("[Workshop Art Pass] FAIL: " + e);
            }
            finally
            {
                Directory.CreateDirectory(AssetRoot);
                File.WriteAllText(ReportPath, log.ToString());
                AssetDatabase.ImportAsset(ReportPath);
            }
        }

        // ------------------------------------------------------------------ install

        public static void Install(StringBuilder log)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var environment = GameObject.Find("ENVIRONMENT - QA Metrology Lab");
            if (environment == null) throw new InvalidOperationException("ENVIRONMENT root is missing.");

            var materials = BuildMaterials(log);
            var meshes = BuildMeshes(log);

            // Keep the two instrument displays (START sits beneath them) and the station / control labels
            // from the Metrology Studio, then retire the rest of that presentation (it is in git and can be
            // regenerated with Metrology Studio > Install Blender Art Refresh).
            // Remember where items were moved to in the editor so a re-install keeps the layout.
            var placed = new Dictionary<string, (Vector3 p, Quaternion r, Vector3 s)>();
            var oldArt = environment.transform.Find(ArtRootName);
            if (oldArt != null)
                foreach (var t in oldArt.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("WS_") && t.parent != oldArt)
                        placed[t.name] = (t.localPosition, t.localRotation, t.localScale);

            var kept = environment.transform.Find(ArtRootName + "/" + KeptGroupName);
            if (kept != null) kept.SetParent(environment.transform, true);
            var previous = environment.transform.Find(ArtRootName);
            if (previous != null) Object.DestroyImmediate(previous.gameObject);
            var metrology = environment.transform.Find(OldArtRootName);
            if (metrology != null)
            {
                if (kept == null)
                {
                    kept = new GameObject(KeptGroupName).transform;
                    kept.SetParent(environment.transform, false);
                }
                foreach (var t in metrology.GetComponentsInChildren<Transform>(true).ToArray())
                {
                    if (t == metrology || t.parent != metrology) continue;
                    if (t.name.StartsWith("PROFILE ") || t.name.StartsWith("INSTRUMENT STATUS ") ||
                        t.name is "Session Control Interaction Hint" or "START Label" or "Control Panel Identity" or
                            "Table Station A1" or "Table Station A2")
                        t.SetParent(kept, true);
                }
                Object.DestroyImmediate(metrology.gameObject);
                log.AppendLine($"Retired '{OldArtRootName}'; kept {kept.childCount} instrument-display and label objects.");
            }

            var root = new GameObject(ArtRootName);
            root.transform.SetParent(environment.transform, false);
            if (kept != null) kept.SetParent(root.transform, true);
            int tris = 0, colliders = 0, kept_layout = 0;
            var groups = new Dictionary<string, Transform>();
            foreach (var (mesh, src) in meshes)
            {
                if (!groups.TryGetValue(src.group, out var parent))
                {
                    parent = new GameObject(src.group).transform;
                    parent.SetParent(root.transform, false);
                    groups[src.group] = parent;
                }
                // multi-part items: an empty item object at the item pivot with one child per part
                if (!string.IsNullOrEmpty(src.part))
                {
                    var holder = parent.Find(src.itemName);
                    if (holder == null)
                    {
                        holder = new GameObject(src.itemName).transform;
                        holder.SetParent(parent, false);
                        holder.localPosition = new Vector3(src.itemPivot[0], src.itemPivot[1], src.itemPivot[2]);
                        if (placed.TryGetValue(src.itemName, out var itemPose)) { Apply(holder, itemPose); kept_layout++; }
                        GameObjectUtility.SetStaticEditorFlags(holder.gameObject, StaticEditorFlags.ContributeGI |
                            StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic |
                            StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
                    }
                    parent = holder;
                }
                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = string.IsNullOrEmpty(src.part)
                    ? new Vector3(src.pivot[0], src.pivot[1], src.pivot[2])
                    : new Vector3(src.pivot[0] - src.itemPivot[0], src.pivot[1] - src.itemPivot[1], src.pivot[2] - src.itemPivot[2]);
                if (placed.TryGetValue(mesh.name, out var pose)) { Apply(go.transform, pose); kept_layout++; }
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = src.submeshes.Select(sm => materials[sm.material]).ToArray();
                mr.shadowCastingMode = src.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = true;
                mr.receiveGI = ReceiveGI.Lightmaps;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                var so = new SerializedObject(mr);
                var scale = so.FindProperty("m_ScaleInLightmap");
                if (scale != null)
                {
                    // detail items (display housings, header) have few-cm trims and bake at 5x density
                    scale.floatValue = src.lightmapScale > 0f ? src.lightmapScale : 1f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic |
                    StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
                // large floor-standing props block walking (static box, never interacts with gameplay scripts)
                if (src.collider)
                {
                    var box = go.AddComponent<BoxCollider>();
                    box.center = mesh.bounds.center;
                    box.size = mesh.bounds.size;
                    colliders++;
                }
                tris += mesh.triangles.Length / 3;
            }
            log.AppendLine($"Art: {meshes.Count} selectable objects in {groups.Count} groups, {tris} triangles, {materials.Count} materials, " +
                           $"{colliders} prop colliders" + (kept_layout > 0 ? $", {kept_layout} kept their edited placement." : "."));

            HideReplacedVisuals(log);
            ConfigureLights(root.transform, log);
            AddProbes(root.transform, log);
            ConfigureLightingSettings(log);
            TuneRenderPipeline(log);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the scene.");
            AssetDatabase.SaveAssets();

            var allRenderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            var allLights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            log.AppendLine($"Scene totals: {allRenderers} renderers (budget 260, static-batched), {allLights} lights (budget 6).");
        }

        static void Apply(Transform t, (Vector3 p, Quaternion r, Vector3 s) pose)
        {
            t.localPosition = pose.p;
            t.localRotation = pose.r;
            t.localScale = pose.s;
        }

        static void HideReplacedVisuals(StringBuilder log)
        {
            int hidden = 0;
            // Old box visuals are replaced by the workshop. Their renderer components are removed (not just
            // disabled) so they no longer count against the 150-renderer budget; every collider stays.
            void HideRenderer(Transform t)
            {
                var r = t.GetComponent<MeshRenderer>();
                if (r == null) return;
                Object.DestroyImmediate(r);
                var mf = t.GetComponent<MeshFilter>();
                if (mf != null && t.GetComponent<MeshCollider>() == null) Object.DestroyImmediate(mf);
                hidden++;
            }
            var env = GameObject.Find("ENVIRONMENT - QA Metrology Lab").transform;
            foreach (var group in new[] { "Room Shell - 5m x 5m x 3m", "Room Scale Safety Boundary - 2.8m x 2.2m", "Professional QA Lab Fixtures" })
            {
                var g = env.Find(group);
                if (g == null) continue;
                foreach (Transform child in g) HideRenderer(child); // colliders on these objects stay active
            }
            // the gameplay bench keeps its colliders; its old box visuals stay hidden (the new bench replaces them)
            var station = GameObject.Find("STATION - Helmet Comparison");
            if (station != null)
            {
                var table = station.transform.Find("Metrology Inspection Table - Top 0.85m");
                if (table != null)
                    foreach (Transform child in table)
                        if (child.name is "Table Top" or "Front Fascia" or "Table Leg" or "Reference Zone Inlay" or "Inspection Zone Inlay")
                            HideRenderer(child);
            }
            log.AppendLine($"Replaced visuals: {hidden} old shell/boundary/fixture/bench renderers removed (their colliders untouched).");
        }

        // ------------------------------------------------------------------ materials and textures

        static Dictionary<string, Material> BuildMaterials(StringBuilder log)
        {
            Directory.CreateDirectory(MaterialRoot);
            ConfigureTextureImporters();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP Lit shader not found.");
            var result = new Dictionary<string, Material>();
            foreach (var kv in Specs)
            {
                var s = kv.Value;
                var path = $"{MaterialRoot}/M_WS_{kv.Key}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = new Material(shader) { name = "M_WS_" + kv.Key };
                    AssetDatabase.CreateAsset(m, path);
                }
                m.shader = shader;
                m.SetColor("_BaseColor", s.color);
                m.SetFloat("_Metallic", s.metallic);
                m.SetFloat("_Smoothness", s.smoothness);
                m.SetFloat("_EnvironmentReflections", 1f);
                m.SetFloat("_SpecularHighlights", 1f);
                m.SetTexture("_BaseMap", null);
                m.SetTexture("_BumpMap", null);
                m.SetTexture("_MetallicGlossMap", null);
                m.DisableKeyword("_NORMALMAP");
                m.DisableKeyword("_METALLICSPECGLOSSMAP");
                if (!string.IsNullOrEmpty(s.tex))
                {
                    m.SetTexture("_BaseMap", Tex(s.tex, "Albedo"));
                    var n = Tex(s.tex, "Normal", optional: true);
                    if (n != null)
                    {
                        m.SetTexture("_BumpMap", n);
                        m.SetFloat("_BumpScale", s.normalScale);
                        m.EnableKeyword("_NORMALMAP");
                    }
                    if (s.mask)
                    {
                        var mask = Tex(s.tex, "Mask", optional: true);
                        if (mask != null)
                        {
                            m.SetTexture("_MetallicGlossMap", mask);
                            m.EnableKeyword("_METALLICSPECGLOSSMAP");
                            m.SetFloat("_SmoothnessTextureChannel", 0f); // metallic alpha
                        }
                    }
                }
                if (s.emission.maxColorComponent > 0f)
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", s.emission);
                    m.SetTexture("_EmissionMap", s.emissionMap ? Tex(s.tex, "Emission") : null);
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                else
                {
                    m.DisableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", Color.black);
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }
                m.enableInstancing = false; // SRP Batcher handles these
                EditorUtility.SetDirty(m);
                result[kv.Key] = m;
            }
            AssetDatabase.SaveAssets();
            log.AppendLine($"Materials: {result.Count} URP Lit materials in {MaterialRoot}.");
            return result;
        }

        static Texture2D Tex(string set, string kind, bool optional = false)
        {
            var path = $"{TextureRoot}/T_WS_{set}_{kind}.png";
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t == null && !optional) throw new FileNotFoundException("Missing texture " + path);
            return t;
        }

        static void ConfigureTextureImporters()
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TextureRoot }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetImporter.GetAtPath(path) is not TextureImporter ti) continue;
                    var file = Path.GetFileNameWithoutExtension(path);
                    bool normal = file.EndsWith("_Normal");
                    bool mask = file.EndsWith("_Mask");
                    bool signs = file.Contains("_Signs_") || file.Contains("_Panels_");
                    bool large = file.Contains("Concrete") || file.Contains("BlockWall") || file.Contains("Wood") || file.Contains("Pegboard");
                    ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    ti.sRGBTexture = !(normal || mask);
                    ti.alphaSource = mask ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                    ti.mipmapEnabled = true;
                    ti.wrapMode = signs ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                    ti.anisoLevel = large ? 4 : 2;
                    ti.filterMode = FilterMode.Trilinear;
                    bool signsEmission = signs && file.EndsWith("_Emission");
                    ti.maxTextureSize = signsEmission ? 1024 : signs ? 2048 : large ? 1024 : 512;
                    ti.textureCompression = TextureImporterCompression.Compressed;
                    var android = ti.GetPlatformTextureSettings("Android");
                    android.overridden = true;
                    android.maxTextureSize = ti.maxTextureSize;
                    android.format = signsEmission ? TextureImporterFormat.ASTC_6x6 : signs ? TextureImporterFormat.ASTC_5x5 :
                        normal ? TextureImporterFormat.ASTC_5x5 : TextureImporterFormat.ASTC_6x6;
                    ti.SetPlatformTextureSettings(android);
                    ti.SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        // ------------------------------------------------------------------ meshes

        static List<(Mesh, MeshSource)> BuildMeshes(StringBuilder log)
        {
            if (!Directory.Exists(SourceRoot)) throw new DirectoryNotFoundException(SourceRoot + " is missing.");
            Directory.CreateDirectory(MeshRoot);
            var list = new List<(Mesh, MeshSource)>();
            foreach (var file in Directory.GetFiles(SourceRoot, "*.mesh.json").OrderBy(f => f))
            {
                var src = JsonUtility.FromJson<MeshSource>(File.ReadAllText(file));
                if (src.submeshes == null || src.submeshes.Length == 0 || src.pivot == null || src.pivot.Length != 3)
                    throw new InvalidOperationException(file + " is not a per-item export; rerun Tools/WorkshopArt/build_workshop.py.");
                foreach (var sm in src.submeshes)
                    if (!Specs.ContainsKey(sm.material)) throw new InvalidOperationException("Unknown material " + sm.material);
                int n = src.positions.Length / 3;
                var v = new Vector3[n];
                var nn = new Vector3[n];
                var uv = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    v[i] = new Vector3(src.positions[3 * i], src.positions[3 * i + 1], src.positions[3 * i + 2]);
                    nn[i] = new Vector3(src.normals[3 * i], src.normals[3 * i + 1], src.normals[3 * i + 2]);
                    uv[i] = new Vector2(src.uv[2 * i], src.uv[2 * i + 1]);
                }
                var mesh = new Mesh { name = src.name };
                mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(v);
                mesh.SetNormals(nn);
                mesh.SetUVs(0, uv);
                mesh.subMeshCount = src.submeshes.Length;
                for (int s = 0; s < src.submeshes.Length; s++) mesh.SetTriangles(src.submeshes[s].triangles, s);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                UnwrapParam.SetDefaults(out var p);
                p.hardAngle = 88f;
                p.packMargin = 4f / 1024f;
                p.angleError = .08f;
                p.areaError = .15f;
                if (!Unwrapping.GenerateSecondaryUVSet(mesh, p))
                    throw new InvalidOperationException("Lightmap UV generation failed for " + src.name);
                mesh.UploadMeshData(false);

                var path = $"{MeshRoot}/{src.name}.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(mesh, existing);
                    Object.DestroyImmediate(mesh);
                    mesh = existing;
                    EditorUtility.SetDirty(mesh);
                }
                else AssetDatabase.CreateAsset(mesh, path);
                list.Add((mesh, src));
            }
            // drop mesh assets of items that no longer exist (e.g. the old per-material merges)
            var current = new HashSet<string>(list.Select(e => e.Item2.name));
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { MeshRoot }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!current.Contains(Path.GetFileNameWithoutExtension(path))) AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();
            if (list.Count == 0) throw new InvalidOperationException("No workshop meshes found in " + SourceRoot);
            log.AppendLine($"Meshes: {list.Count} built from {SourceRoot} with generated lightmap UVs.");
            return list;
        }

        // ------------------------------------------------------------------ lights, probes, settings

        static void ConfigureLights(Transform artRoot, StringBuilder log)
        {
            var group = GameObject.Find("Lighting - 5 Lights Total");
            if (group == null) throw new InvalidOperationException("'Lighting - 5 Lights Total' is missing.");
            Light Get(string n)
            {
                var t = group.transform.Find(n);
                if (t == null) throw new InvalidOperationException("Light missing: " + n);
                return t.GetComponent<Light>();
            }

            // Main light: overhead, Mixed (Subtractive). Bakes into static surfaces and gives the helmets,
            // scanner and hands real-time direct light plus a contact shadow on the baked bench.
            var main = Get("Directional - Soft Lab Fill");
            main.type = LightType.Directional;
            main.lightmapBakeType = LightmapBakeType.Mixed;
            main.transform.rotation = Quaternion.Euler(72f, 28f, 0f);
            main.color = new Color(1f, .96f, .90f);
            main.intensity = .65f;
            main.bounceIntensity = 1f;
            main.shadows = LightShadows.Soft;
            main.shadowStrength = .75f;
            main.shadowBias = .03f;
            main.shadowNormalBias = .3f;
            RenderSettings.sun = main;

            // Linear LED fixtures: baked rectangular area lights under each emissive diffuser.
            foreach (var (n, x) in new[] { ("Panel Wash Left", -.9f), ("Panel Wash Right", .9f) })
            {
                var l = Get(n);
                l.type = LightType.Rectangle;
                l.lightmapBakeType = LightmapBakeType.Baked;
                l.transform.position = new Vector3(x, 2.645f, -.2f);
                l.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                l.areaSize = new Vector2(.10f, 3.2f);
                l.color = new Color(1f, .95f, .88f);
                l.intensity = 11f;
                l.bounceIntensity = 1.2f;
                l.shadows = LightShadows.Soft;
            }

            // Pendant inspection spots over A1 / A2: baked pools of light on the bench.
            foreach (var (n, x) in new[] { ("A1 Inspection Spot", -.75f), ("A2 Inspection Spot", .75f) })
            {
                var l = Get(n);
                l.type = LightType.Spot;
                l.lightmapBakeType = LightmapBakeType.Baked;
                l.transform.position = new Vector3(x, 2.40f, .32f);
                l.transform.rotation = Quaternion.Euler(84f, 0f, 0f);
                l.spotAngle = 70f;
                l.innerSpotAngle = 35f;
                l.range = 4f;
                l.color = new Color(1f, .97f, .92f);
                l.intensity = 2.6f;
                l.bounceIntensity = 1f;
                l.shadows = LightShadows.Soft;
                l.shapeRadius = .06f;
            }
            log.AppendLine("Lights: 1 mixed overhead directional (subtractive), 2 baked area lights, 2 baked spots; scanner light unchanged.");
        }

        static void AddProbes(Transform root, StringBuilder log)
        {
            // light probes: coarse room grid plus a denser grid around the bench where the helmets move
            var probes = new List<Vector3>();
            for (float x = -2.2f; x <= 2.21f; x += .55f)
                for (float z = -2.2f; z <= 2.21f; z += .55f)
                    foreach (var y in new[] { .25f, 1.0f, 1.7f, 2.4f })
                        probes.Add(new Vector3(x, y, z));
            for (float x = -1.0f; x <= 1.01f; x += .25f)
                for (float z = -.4f; z <= 1.21f; z += .3f)
                    foreach (var y in new[] { .92f, 1.15f, 1.40f })
                        probes.Add(new Vector3(x, y, z));
            var lpg = new GameObject("Light Probes - Workshop").AddComponent<LightProbeGroup>();
            lpg.transform.SetParent(root, false);
            lpg.probePositions = probes.Distinct().ToArray();

            ReflectionProbe Probe(string name, Vector3 center, Vector3 size, int importance, float blend)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.position = center;
                var rp = go.AddComponent<ReflectionProbe>();
                rp.mode = ReflectionProbeMode.Baked;
                rp.size = size;
                rp.boxProjection = true;
                rp.resolution = 256;
                rp.hdr = false;
                rp.importance = importance;
                rp.blendDistance = blend;
                rp.nearClipPlane = .05f;
                rp.clearFlags = ReflectionProbeClearFlags.SolidColor;
                rp.backgroundColor = new Color(.2f, .2f, .2f);
                return rp;
            }
            Probe("Reflection Probe - Room", new Vector3(0f, 1.55f, 0f), new Vector3(4.88f, 2.97f, 4.88f), 1, .5f);
            Probe("Reflection Probe - Inspection Bench", new Vector3(0f, 1.25f, .45f), new Vector3(2.4f, 1.3f, 2.0f), 2, .35f);
            log.AppendLine($"Probes: {lpg.probePositions.Length} light probes, 2 box-projected baked reflection probes (256 px).");
        }

        static void ConfigureLightingSettings(StringBuilder log)
        {
            var path = AssetRoot + "/WorkshopLighting.lighting";
            var ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(path);
            if (ls == null)
            {
                ls = new LightingSettings { name = "WorkshopLighting" };
                AssetDatabase.CreateAsset(ls, path);
            }
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.mixedBakeMode = MixedLightingMode.Subtractive;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.lightmapResolution = 24f;
            ls.lightmapPadding = 4;
            ls.lightmapMaxSize = 2048;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.ao = true;
            ls.aoMaxDistance = .45f;
            ls.aoExponentIndirect = 1f;
            ls.aoExponentDirect = .25f;
            ls.directSampleCount = 64;
            ls.indirectSampleCount = 512;
            ls.environmentSampleCount = 128;
            ls.maxBounces = 3;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            ls.albedoBoost = 1f;
            ls.indirectScale = 1.15f;
            EditorUtility.SetDirty(ls);
            Lightmapping.lightingSettings = ls;

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.10f, .10f, .11f);
            RenderSettings.subtractiveShadowColor = new Color(.46f, .46f, .50f);
            RenderSettings.reflectionIntensity = .8f;
            RenderSettings.fog = false;
            log.AppendLine("Lighting: baked GI (Progressive GPU, 24 texels/m, AO, 3 bounces), Subtractive mixed mode.");
        }

        static void TuneRenderPipeline(StringBuilder log)
        {
            if (GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = 5f;  // sharper real-time contact shadows for the held items
                EditorUtility.SetDirty(urp);
                log.AppendLine($"URP: {urp.name} shadow distance 5 m (MSAA {urp.msaaSampleCount}x, HDR {urp.supportsHDR}).");
            }
        }

        // ------------------------------------------------------------------ bake

        static void Bake(StringBuilder log)
        {
            var sw = Stopwatch.StartNew();
            Lightmapping.Clear();
            if (!Lightmapping.Bake())
            {
                // GPU lightmapper can fail on unsupported hardware; retry on the CPU
                Lightmapping.lightingSettings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
                if (!Lightmapping.Bake()) throw new InvalidOperationException("Lightmap bake failed (GPU and CPU).");
                log.AppendLine("Bake: GPU lightmapper unavailable, used CPU.");
            }
            var room = GameObject.Find("Reflection Probe - Room")?.GetComponent<ReflectionProbe>();
            if (room != null && room.bakedTexture != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = room.bakedTexture;
            }
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            log.AppendLine($"Bake: {LightmapSettings.lightmaps.Length} lightmap(s) in {sw.Elapsed.TotalSeconds:F0} s.");
        }

        // ------------------------------------------------------------------ previews

        public static readonly (string name, Vector3 pos, Vector3 look, float fov)[] Views =
        {
            ("Workshop_Arrival", new Vector3(0f, 1.68f, -1.72f), new Vector3(0f, 1.35f, .85f), 76f),
            ("Workshop_Workbench", new Vector3(-1.70f, 1.56f, -.55f), new Vector3(0f, 1.12f, .72f), 72f),
            ("Workshop_LeftWall", new Vector3(1.2f, 1.6f, -.4f), new Vector3(-2.4f, 1.3f, .6f), 72f),
            ("Workshop_RightWall", new Vector3(-1.1f, 1.6f, -.6f), new Vector3(2.4f, 1.3f, .4f), 72f),
            ("Workshop_Behind", new Vector3(.2f, 1.6f, 1.4f), new Vector3(-.5f, 1.2f, -2.4f), 72f),
            ("Workshop_HelmetDetail", new Vector3(.15f, 1.32f, -.05f), new Vector3(0f, 1.0f, .6f), 50f),
        };

        public static void CapturePreviews(StringBuilder log)
        {
            Directory.CreateDirectory(PreviewRoot);
            // The first render after a bake can run before lightmaps are bound; warm up once and discard.
            Capture(null, Views[0].pos, Views[0].look, Views[0].fov);
            foreach (var v in Views) Capture(v.name, v.pos, v.look, v.fov);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            log.AppendLine($"Previews: {Views.Length} images in {PreviewRoot}/Workshop_*.png");
        }

        static void Capture(string name, Vector3 position, Vector3 lookAt, float fov)
        {
            var camera = new GameObject("Workshop preview camera").AddComponent<Camera>();
            camera.transform.position = position;
            camera.transform.LookAt(lookAt);
            camera.fieldOfView = fov;
            camera.nearClipPlane = .03f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            var target = new RenderTexture(1280, 960, 24) { antiAliasing = 4 };
            camera.targetTexture = target;
            camera.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0);
            image.Apply();
            if (name != null) File.WriteAllBytes($"{PreviewRoot}/{name}.png", image.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(camera.gameObject);
        }

        // ------------------------------------------------------------------ one-shot trigger file

        /// <summary>Runs only the art/visual acceptance checks of the Metrology Studio suite (reflection),
        /// for use while the legacy core validator still expects ten defects instead of twelve.</summary>
        public static void VerifyArtOnly()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var report = new List<string>();
            var method = typeof(ArtRefreshVerifier).GetMethod("VerifyVisuals",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            try
            {
                method.Invoke(null, new object[] { report });
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                report.Add("FAIL  " + e.InnerException?.Message);
                File.WriteAllText(AssetRoot + "/ArtChecks.txt", string.Join("\n", report));
                throw e.InnerException ?? e;
            }
            finally
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            File.WriteAllText(AssetRoot + "/ArtChecks.txt", string.Join("\n", report));
        }

        /// <summary>Writes the largest assets of the last player build to BuildSizeReport.txt.</summary>
        public static void DumpLastBuildReport()
        {
            const string copy = AssetRoot + "/LastBuild.buildreport";
            File.Copy("Library/LastBuild.buildreport", copy, true);
            AssetDatabase.ImportAsset(copy, ImportAssetOptions.ForceSynchronousImport);
            try
            {
                var report = AssetDatabase.LoadAssetAtPath<UnityEditor.Build.Reporting.BuildReport>(copy);
                if (report == null) throw new InvalidOperationException("Could not load the last build report.");
                var sb = new StringBuilder();
                sb.AppendLine($"Total: {report.summary.totalSize / 1048576.0:F1} MB, options {report.summary.options}, platform {report.summary.platform}");
                foreach (var f in report.GetFiles().OrderByDescending(f => f.size).Take(15))
                    sb.AppendLine($"FILE {f.size / 1048576.0,9:F1} MB  {f.role,-24} {f.path}");
                var assets = report.packedAssets.SelectMany(p => p.contents)
                    .GroupBy(c => c.sourceAssetPath)
                    .Select(g => (path: g.Key, size: g.Sum(c => (long)c.packedSize), type: g.First().type?.Name))
                    .OrderByDescending(a => a.size).Take(60);
                foreach (var a in assets)
                    sb.AppendLine($"ASSET {a.size / 1048576.0,9:F2} MB  {a.type,-16} {a.path}");
                File.WriteAllText(AssetRoot + "/BuildSizeReport.txt", sb.ToString());
            }
            finally
            {
                AssetDatabase.DeleteAsset(copy);
            }
        }

        static void RunLogged(Action<StringBuilder> step)
        {
            var log = new StringBuilder();
            try { step(log); }
            finally
            {
                Directory.CreateDirectory("Builds/Review");
                File.AppendAllText("Builds/Review/pass_log.txt", $"--- {DateTime.Now:yyyy-MM-dd HH:mm}\n{log}");
            }
        }

        static void RunAndRecord(string label, Action action, bool append = false)
        {
            var path = AssetRoot + "/TriggerResult.txt";
            var sw = Stopwatch.StartNew();
            void Write(string text)
            {
                if (append) File.AppendAllText(path, text); else File.WriteAllText(path, text);
            }
            try
            {
                action();
                Write($"{label}: PASS in {sw.Elapsed.TotalSeconds:F0} s ({DateTime.Now:yyyy-MM-dd HH:mm})\n");
            }
            catch (Exception e)
            {
                Write($"{label}: FAIL after {sw.Elapsed.TotalSeconds:F0} s ({DateTime.Now:yyyy-MM-dd HH:mm})\n{e}\n");
                Debug.LogError($"[Workshop Art Pass] {label} failed: {e}");
            }
        }

        [InitializeOnLoadMethod]
        static void RunFromTriggerFile()
        {
            if (Application.isBatchMode || !File.Exists(TriggerFile)) return;
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(TriggerFile)) return;
                var mode = File.ReadAllText(TriggerFile).Trim().ToLowerInvariant();
                File.Delete(TriggerFile);
                if (File.Exists(TriggerFile + ".meta")) File.Delete(TriggerFile + ".meta");
                AssetDatabase.Refresh();
                // Tokens run in order, e.g. "install verify-art build-apk build-report".
                var tokens = mode.Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0 || tokens[0] == "install-bake-preview") tokens = new[] { "install" };
                File.WriteAllText(AssetRoot + "/TriggerResult.txt", "");
                foreach (var token in tokens)
                {
                    switch (token)
                    {
                        case "install": Run(bake: true, previews: true); break;
                        case "install-no-bake": Run(bake: false, previews: true); break;
                        case "bake-only": BakeOnlyMenu(); break;
                        case "verify": RunAndRecord("verify", ArtRefreshVerifier.Verify, append: true); break;
                        case "verify-art": RunAndRecord("verify-art", VerifyArtOnly, append: true); break;
                        case "build-apk": RunAndRecord("build-apk", LessonNarrationInstaller.Build, append: true); break;
                        case "build-report": RunAndRecord("build-report", DumpLastBuildReport, append: true); break;
                        case "markers": RunAndRecord("markers", () => DefectMarkerInstaller.Install(true), append: true); break;
                        case "verify-scanner": RunAndRecord("verify-scanner", ScannerReliabilityVerifier.Verify, append: true); break;
                        case "verify-holes": RunAndRecord("verify-holes", ExteriorHoleAccessibilityVerifier.Verify, append: true); break;
                        case "verify-controls": RunAndRecord("verify-controls", SessionControlsVerifier.Verify, append: true); break;
                        case "restyle": RunAndRecord("restyle", () => RunLogged(ScannerAndDisplayPass.Run), append: true); break;
                        case "review": RunAndRecord("review", () => RunLogged(ScannerAndDisplayPass.RenderReview), append: true); break;
                    }
                }
            };
        }
    }
}
