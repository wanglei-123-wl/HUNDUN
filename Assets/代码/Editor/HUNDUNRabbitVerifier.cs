using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class HUNDUNRabbitVerifier
{
    const string Output = "Logs/RabbitImport-20261214";

    const string RequestPath = "Temp/HUNDUNRabbitVerifier.request";
    static double nextPoll;
    static HUNDUNRabbitVerifier() { EditorApplication.update += Poll; }
    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < nextPoll) return;
        nextPoll = EditorApplication.timeSinceStartup + 1;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
            EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(RequestPath)) return;
        File.Delete(RequestPath);
        try { ValidateBatch(); }
        catch (Exception e) { Debug.LogError("HUNDUN_RABBIT_VALIDATION_FAILED: " + e); }
    }

    static readonly string[] Names = { "兔" };
    static readonly string[] Roots = { "Assets/美术/怪物模型/兔" };

    [Serializable] public class ClipRecord
    {
        public string model;
        public string[] clips;
    }
    [Serializable] public class PackageRecord
    {
        public string name, sourceRoot, packageFile;
        public string[] sourceFiles, exportedAssets, externalAssets, packageDependencies;
        public List<ClipRecord> animationCatalog = new List<ClipRecord>();
    }
    [Serializable] public class ExportReport
    {
        public string unityVersion, renderPipeline;
        public bool success;
        public List<PackageRecord> packages = new List<PackageRecord>();
        public List<string> issues = new List<string>();
    }
    [Serializable] public class ValidationReport
    {
        public string unityVersion, renderPipeline;
        public bool success;
        public int models, prefabs, scenes, materials, animationClips, controllers;
        public List<string> issues = new List<string>();
        public List<ClipRecord> animationCatalog = new List<ClipRecord>();
    }

    public static void ExportBatch()
    {
        Directory.CreateDirectory(Output);
        var report = new ExportReport { unityVersion = Application.unityVersion,
            renderPipeline = "Universal Render Pipeline 14.0.12" };
        try
        {
            string[] allPaths = AssetDatabase.GetAllAssetPaths();
            for (int i = 0; i < Names.Length; i++)
            {
                string root = Roots[i];
                if (!AssetDatabase.IsValidFolder(root)) throw new DirectoryNotFoundException(root);
                string[] files = allPaths.Where(p => p.StartsWith(root + "/", StringComparison.Ordinal) && !Directory.Exists(p))
                    .OrderBy(p => p, StringComparer.Ordinal).ToArray();
                var dependencies = AssetDatabase.GetDependencies(files, true);
                var closure = new HashSet<string>(files, StringComparer.Ordinal);
                foreach (string p in dependencies)
                    if (p.StartsWith("Assets/", StringComparison.Ordinal)) closure.Add(p);
                foreach (string p in closure.ToArray())
                {
                    string parent = Path.GetDirectoryName(p)?.Replace('\\', '/');
                    while (!string.IsNullOrEmpty(parent) && parent != "Assets")
                    {
                        closure.Add(parent);
                        parent = Path.GetDirectoryName(parent)?.Replace('\\', '/');
                    }
                }
                var entry = new PackageRecord { name = Names[i], sourceRoot = root,
                    packageFile = Names[i] + ".unitypackage", sourceFiles = files,
                    exportedAssets = closure.OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                    externalAssets = dependencies.Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && !p.StartsWith(root + "/", StringComparison.Ordinal) && p != root)
                        .OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                    packageDependencies = dependencies.Where(p => p.StartsWith("Packages/", StringComparison.Ordinal))
                        .OrderBy(p => p, StringComparer.Ordinal).ToArray() };
                foreach (string p in files.Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)))
                {
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(p) == null) throw new InvalidOperationException("Model failed to load: " + p);
                    entry.animationCatalog.Add(GetClips(p));
                }
                string destination = Path.Combine(Output, entry.packageFile);
                if (File.Exists(destination)) throw new IOException("Refusing to overwrite an existing export: " + destination);
                // Use an explicit recursive dependency closure. URP/UGUI package
                // sources are supplied by Package Manager in the receiving project.
                AssetDatabase.ExportPackage(entry.exportedAssets, destination, ExportPackageOptions.Default);
                if (!File.Exists(destination) || new FileInfo(destination).Length == 0) throw new IOException("Export missing: " + destination);
                report.packages.Add(entry);
                Debug.Log("ANIMAL_PACKAGE_EXPORTED: " + destination);
            }
            report.success = true;
        }
        catch (Exception ex) { report.issues.Add(ex.ToString()); }
        File.WriteAllText(Path.Combine(Output, "manifest.json"), JsonUtility.ToJson(report, true));
        if (!report.success) throw new InvalidOperationException("Animal export failed; see manifest.json.");
    }

    static ClipRecord GetClips(string path)
    {
        return new ClipRecord { model = path, clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).Select(c => c.name).OrderBy(n => n, StringComparer.Ordinal).ToArray() };
    }

    public static void ValidatePackageContainersBatch()
    {
        foreach (string name in Names)
        {
            string package = Path.Combine(Output, name + ".unitypackage");
            AssetDatabase.ImportPackage(package, false);
            Debug.Log("ANIMAL_NATIVE_PACKAGE_IMPORTED: " + package);
        }
        ValidateBatch();
    }

    public static void ValidateBatch()
    {
        Directory.CreateDirectory(Output);
        var report = new ValidationReport { unityVersion = Application.unityVersion,
            renderPipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null ? "Built-in" :
                UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.GetType().FullName };
        try
        {
            var export = JsonUtility.FromJson<ExportReport>(File.ReadAllText(Path.Combine(Output, "manifest.json")));
            foreach (var item in export.packages)
            {
                foreach (string p in item.exportedAssets)
                {
                    if (!File.Exists(p) && !Directory.Exists(p)) report.issues.Add("Exported dependency missing: " + p);
                }
            }
            string[] paths = export.packages.SelectMany(p => p.exportedAssets).Distinct(StringComparer.Ordinal)
                .Where(p => File.Exists(p)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            foreach (string p in paths)
            {
                switch (Path.GetExtension(p).ToLowerInvariant())
                {
                    case ".fbx":
                        report.models++;
                        if (AssetDatabase.LoadAssetAtPath<GameObject>(p) == null) report.issues.Add("Model failed to import: " + p);
                        var clips = GetClips(p);
                        report.animationCatalog.Add(clips);
                        report.animationClips += clips.clips.Length;
                        break;
                    case ".mat":
                        report.materials++;
                        var material = AssetDatabase.LoadAssetAtPath<Material>(p);
                        if (material == null || material.shader == null || !material.shader.isSupported ||
                            !string.IsNullOrEmpty(material.GetTag("RenderPipeline", false, "")))
                            report.issues.Add("Invalid material or Built-in shader: " + p);
                        else if (!material.HasProperty("_MainTex") || material.GetTexture("_MainTex") == null)
                            report.issues.Add("Base texture missing: " + p);
                        break;
                    case ".controller":
                        report.controllers++;
                        var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(p);
                        if (controller == null || controller.animationClips.Length == 0) report.issues.Add("Animation controller missing clips: " + p);
                        break;
                    case ".prefab":
                        report.prefabs++;
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                        if (prefab == null) report.issues.Add("Prefab failed to import: " + p);
                        else CheckHierarchy(prefab, p, report);
                        break;
                    case ".unity":
                        report.scenes++;
                        var method = typeof(EditorSceneManager).GetMethod("OpenPreviewScene", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                            null, new[] { typeof(string) }, null);
                        if (method == null) throw new MissingMethodException("OpenPreviewScene");
                        var scene = (UnityEngine.SceneManagement.Scene)method.Invoke(null, new object[] { p });
                        try { foreach (var go in scene.GetRootGameObjects()) CheckHierarchy(go, p, report); }
                        finally { EditorSceneManager.ClosePreviewScene(scene); }
                        break;
                }
            }
            // Embedded animation clips must survive the export/import unchanged.
            foreach (var item in export.packages)
                foreach (var old in item.animationCatalog)
                {
                    var current = GetClips(old.model);
                    if (!old.clips.SequenceEqual(current.clips)) report.issues.Add("Animation clip list changed: " + old.model);
                }
            report.success = report.issues.Count == 0;
        }
        catch (Exception ex) { report.issues.Add(ex.ToString()); }
        File.WriteAllText(Path.Combine(Output, "validation.json"), JsonUtility.ToJson(report, true));
        Debug.Log("ANIMAL_IMPORT_VALIDATION: success=" + report.success + "; issues=" + report.issues.Count);
        if (!report.success) throw new InvalidOperationException("Animal import validation failed; see validation.json.");
    }

    static void CheckHierarchy(GameObject root, string assetPath, ValidationReport report)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) != 0)
                report.issues.Add("Missing script: " + assetPath + " / " + t.name);
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r is SkinnedMeshRenderer skinned && skinned.sharedMesh == null) report.issues.Add("Missing mesh: " + assetPath + " / " + r.name);
            if (r is MeshRenderer && r.GetComponent<MeshFilter>()?.sharedMesh == null) report.issues.Add("Missing mesh: " + assetPath + " / " + r.name);
            foreach (var m in r.sharedMaterials)
                if (m == null || m.shader == null || !m.shader.isSupported) report.issues.Add("Missing renderer material: " + assetPath + " / " + r.name);
        }
    }
}
