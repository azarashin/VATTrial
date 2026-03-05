// Assets/Editor/VertexAnimationTextureBaker.cs
// + Export reference mesh asset baked at t=0

using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public class VertexAnimationTextureBaker : EditorWindow
{
    [SerializeField] private GameObject targetRoot;
    [SerializeField] private SkinnedMeshRenderer skinnedMeshRenderer;
    [SerializeField] private AnimationClip[] clips;

    [SerializeField] private int sampleFps = 30;
    [SerializeField] private bool includeLastFrame = true;

    // Space choice
    [SerializeField] private bool bakeInWorldSpace = false; // false = local space to targetRoot (recommended for instancing)

    // Output
    [SerializeField] private DefaultAsset outputFolder;
    [SerializeField] private bool validateVertexCount = true;

    // NEW: export reference mesh
    [SerializeField] private bool exportReferenceMeshAsset = true;
    [SerializeField] private string referenceMeshFileName = "VAT_RefMesh"; // .asset (unique path auto)

    [MenuItem("Tools/VAT/Vertex Animation Texture Baker")]
    public static void Open()
    {
        var w = GetWindow<VertexAnimationTextureBaker>("VAT Baker");
        w.minSize = new Vector2(520, 420);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Target", EditorStyles.boldLabel);
        targetRoot = (GameObject)EditorGUILayout.ObjectField("Target Root", targetRoot, typeof(GameObject), true);

        using (new EditorGUI.DisabledScope(targetRoot == null))
        {
            if (GUILayout.Button("Auto Find SkinnedMeshRenderer"))
            {
                skinnedMeshRenderer = targetRoot != null ? targetRoot.GetComponentInChildren<SkinnedMeshRenderer>() : null;
            }
        }

        skinnedMeshRenderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField("SkinnedMeshRenderer", skinnedMeshRenderer, typeof(SkinnedMeshRenderer), true);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Clips (multiple)", EditorStyles.boldLabel);

        var so = new SerializedObject(this);
        EditorGUILayout.PropertyField(so.FindProperty("clips"), true);
        so.ApplyModifiedProperties();

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Sampling", EditorStyles.boldLabel);
        sampleFps = EditorGUILayout.IntSlider("Sample FPS", sampleFps, 1, 120);
        includeLastFrame = EditorGUILayout.ToggleLeft("Include Last Frame (t = length)", includeLastFrame);
        bakeInWorldSpace = EditorGUILayout.ToggleLeft("Bake In World Space (OFF = Root Local)", bakeInWorldSpace);
        validateVertexCount = EditorGUILayout.ToggleLeft("Validate Vertex Count", validateVertexCount);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
        outputFolder = (DefaultAsset)EditorGUILayout.ObjectField("Output Folder", outputFolder, typeof(DefaultAsset), false);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Reference Mesh (NEW)", EditorStyles.boldLabel);
        exportReferenceMeshAsset = EditorGUILayout.ToggleLeft("Export BakeMesh(t=0) as MeshAsset (.asset)", exportReferenceMeshAsset);
        using (new EditorGUI.DisabledScope(!exportReferenceMeshAsset))
        {
            referenceMeshFileName = EditorGUILayout.TextField("Mesh Asset Base Name", referenceMeshFileName);
        }

        EditorGUILayout.Space(12);

        using (new EditorGUI.DisabledScope(!CanBake()))
        {
            if (GUILayout.Button("Bake VAT (All Clips)", GUILayout.Height(36)))
            {
                BakeAll();
            }
        }

        EditorGUILayout.Space(8);
        EditorGUILayout.HelpBox(
            "Reference Mesh export:\n" +
            "- Saves a Mesh asset baked at t=0 (from the first clip) so MeshFilter can use it for playback.\n" +
            "- VAT playback requires the Mesh vertex order/count to match the baked VAT width.\n",
            MessageType.Info
        );
    }

    private bool CanBake()
    {
        if (skinnedMeshRenderer == null) return false;
        if (targetRoot == null) return false;
        if (clips == null || clips.Length == 0 || clips.Any(c => c == null)) return false;
        if (outputFolder == null) return false;
        if (sampleFps <= 0) return false;
        return true;
    }

    private void BakeAll()
    {
        string outPath = AssetDatabase.GetAssetPath(outputFolder);
        if (string.IsNullOrEmpty(outPath) || !AssetDatabase.IsValidFolder(outPath))
        {
            Debug.LogError("Invalid output folder.");
            return;
        }

        GameObject temp = null;
        try
        {
            temp = InstantiateForBaking(targetRoot);
            var tempSMR = FindCorrespondingSMR(temp, targetRoot, skinnedMeshRenderer);
            if (tempSMR == null)
            {
                Debug.LogError("Temp instance does not contain SkinnedMeshRenderer.");
                return;
            }

            // Start AnimationMode for sampling
            AnimationMode.StartAnimationMode();

            // Bake reference mesh at t=0 of first clip (NEW)
            if (exportReferenceMeshAsset)
            {
                ExportReferenceMeshAtZero(
                    temp,
                    tempSMR,
                    clips[0],
                    outPath,
                    referenceMeshFileName
                );
            }

            // Determine reference vertex count
            var bakedMesh = new Mesh { name = "VAT_BakedMesh_Temp" };
            SampleClip(temp, clips[0], 0f);
            tempSMR.BakeMesh(bakedMesh);
            int refVtxCount = bakedMesh.vertexCount;
            if (refVtxCount <= 0)
            {
                Debug.LogError("Baked mesh has 0 vertices.");
                return;
            }

            Transform rootTr = temp.transform;

            for (int i = 0; i < clips.Length; i++)
            {
                var clip = clips[i];
                if (clip == null) continue;

                EditorUtility.DisplayProgressBar("VAT Baking", $"Baking {clip.name} ({i + 1}/{clips.Length})", (float)i / clips.Length);

                BakeClipToVat(
                    temp,
                    tempSMR,
                    rootTr,
                    clip,
                    sampleFps,
                    includeLastFrame,
                    bakeInWorldSpace,
                    validateVertexCount ? refVtxCount : -1,
                    outPath
                );
            }

            DestroyImmediate(bakedMesh);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        finally
        {
            AnimationMode.StopAnimationMode();
            EditorUtility.ClearProgressBar();

            if (temp != null) DestroyImmediate(temp);
            AssetDatabase.Refresh();
        }

        Debug.Log("VAT bake complete.");
    }

    // NEW: export baked mesh asset at t=0
    private static void ExportReferenceMeshAtZero(GameObject root, SkinnedMeshRenderer smr, AnimationClip clip, string outFolderPath, string baseName)
    {
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "VAT_RefMesh";

        SampleClip(root, clip, 0f);

        var mesh = new Mesh { name = $"{baseName}_Temp" };
        smr.BakeMesh(mesh);

        if (mesh.vertexCount <= 0)
        {
            Debug.LogWarning("[VAT] Reference mesh export skipped: baked mesh has 0 vertices.");
            DestroyImmediate(mesh);
            return;
        }
        Vector2[] uv1 = new Vector2[mesh.vertexCount];
        for(int i=0;i < uv1.Length; i++)
        {
            uv1[i] = new Vector2(i, 0); // vertex index in x, dummy in y
        }
        mesh.SetUVs(1, uv1); // UV1に頂点インデックスを入れておく（VAT再生時の参照用）

        // Create .asset in the output folder (unique path)
        string assetPath = Path.Combine(outFolderPath, $"{baseName}.asset").Replace("\\", "/");
        assetPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);

        // Important: CreateAsset takes ownership, so create a copy for asset
        var meshAsset = UnityEngine.Object.Instantiate(mesh);
        meshAsset.name = Path.GetFileNameWithoutExtension(assetPath);

        AssetDatabase.CreateAsset(meshAsset, assetPath);
        AssetDatabase.SaveAssets();

        Debug.Log($"[VAT] Exported reference mesh asset: {assetPath} (vtx={mesh.vertexCount})");

        DestroyImmediate(mesh);
    }

    private static GameObject InstantiateForBaking(GameObject src)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(PrefabUtility.GetCorrespondingObjectFromSource(src) ?? src);
        if (go == null) go = GameObject.Instantiate(src);

        go.hideFlags = HideFlags.HideAndDontSave;

        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        return go;
    }

    private static void BakeClipToVat(
        GameObject root,
        SkinnedMeshRenderer smr,
        Transform rootTr,
        AnimationClip clip,
        int fps,
        bool includeLast,
        bool worldSpace,
        int expectedVertexCountOrMinusOne,
        string outFolderPath
    )
    {
        float length = Mathf.Max(clip.length, 0.0001f);

        int frameCount = Mathf.CeilToInt(length * fps) + (includeLast ? 1 : 0);
        frameCount = Mathf.Max(frameCount, 1);

        var bakeMesh = new Mesh { name = $"VAT_{clip.name}_TempMesh" };

        // Sample at time 0
        SampleClip(root, clip, 0f);
        smr.BakeMesh(bakeMesh);
        int vertexCount = bakeMesh.vertexCount;

        if (expectedVertexCountOrMinusOne >= 0 && vertexCount != expectedVertexCountOrMinusOne)
        {
            throw new InvalidOperationException(
                $"Vertex count mismatch on clip {clip.name}. Expected {expectedVertexCountOrMinusOne}, got {vertexCount}."
            );
        }

        var posTex = new Texture2D(vertexCount, frameCount, TextureFormat.RGBAHalf, false, true);
        var nrmTex = new Texture2D(vertexCount, frameCount, TextureFormat.RGBAHalf, false, true);
        posTex.wrapMode = TextureWrapMode.Clamp;
        nrmTex.wrapMode = TextureWrapMode.Clamp;
        posTex.filterMode = FilterMode.Point;
        nrmTex.filterMode = FilterMode.Point;

        var posRow = new Color[vertexCount];
        var nrmRow = new Color[vertexCount];

        Matrix4x4 worldToRoot = rootTr.worldToLocalMatrix;

        for (int f = 0; f < frameCount; f++)
        {
            float t = (frameCount == 1) ? 0f : ((float)f / (includeLast ? (frameCount - 1) : frameCount)) * length;
            t = Mathf.Clamp(t, 0f, length);

            SampleClip(root, clip, t);
            smr.BakeMesh(bakeMesh);

            if (expectedVertexCountOrMinusOne >= 0 && bakeMesh.vertexCount != expectedVertexCountOrMinusOne)
            {
                throw new InvalidOperationException(
                    $"Vertex count changed during sampling on clip {clip.name} at frame {f}. " +
                    $"Expected {expectedVertexCountOrMinusOne}, got {bakeMesh.vertexCount}."
                );
            }

            var vtx = bakeMesh.vertices;
            var nrm = bakeMesh.normals;
            if (nrm == null || nrm.Length != vertexCount)
            {
                bakeMesh.RecalculateNormals();
                nrm = bakeMesh.normals;
            }

            for (int i = 0; i < vertexCount; i++)
            {
                Vector3 p = vtx[i];
                Vector3 n = nrm[i];

                if (worldSpace)
                {
                    var m = smr.localToWorldMatrix;
                    p = m.MultiplyPoint3x4(p);
                    n = m.MultiplyVector(n).normalized;
                }
                else
                {
                    var m = smr.localToWorldMatrix;
                    Vector3 wp = m.MultiplyPoint3x4(p);
                    Vector3 wn = m.MultiplyVector(n).normalized;

                    p = worldToRoot.MultiplyPoint3x4(wp);
                    n = worldToRoot.MultiplyVector(wn).normalized;
                }

                posRow[i] = new Color(p.x, p.y, p.z, 1f);
                nrmRow[i] = new Color(n.x, n.y, n.z, 1f);
            }

            posTex.SetPixels(0, f, vertexCount, 1, posRow);
            nrmTex.SetPixels(0, f, vertexCount, 1, nrmRow);
        }

        posTex.Apply(false, false);
        nrmTex.Apply(false, false);

        string safeName = MakeSafeFileName(clip.name);
        string posPath = Path.Combine(outFolderPath, $"{safeName}_pos.exr").Replace("\\", "/");
        string nrmPath = Path.Combine(outFolderPath, $"{safeName}_nrm.exr").Replace("\\", "/");
        string metaPath = Path.Combine(outFolderPath, $"{safeName}_meta.json").Replace("\\", "/");

        WriteEXR(posPath, posTex);
        WriteEXR(nrmPath, nrmTex);

        var meta = new VatMeta
        {
            clipName = clip.name,
            fps = fps,
            length = length,
            frameCount = frameCount,
            vertexCount = vertexCount,
            texturePos = Path.GetFileName(posPath),
            textureNrm = Path.GetFileName(nrmPath),
            space = worldSpace ? "world" : "root_local",
        };
        File.WriteAllText(metaPath, JsonUtility.ToJson(meta, true), Encoding.UTF8);

        UnityEngine.Object.DestroyImmediate(posTex);
        UnityEngine.Object.DestroyImmediate(nrmTex);
        UnityEngine.Object.DestroyImmediate(bakeMesh);

        Debug.Log($"[VAT] Baked '{clip.name}' -> {posPath}, {nrmPath}, {metaPath}");
    }

    private static void SampleClip(GameObject root, AnimationClip clip, float time)
    {
        AnimationMode.SampleAnimationClip(root, clip, time);
    }

    private static void WriteEXR(string assetPath, Texture2D tex)
    {
        var bytes = tex.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat);
        File.WriteAllBytes(assetPath, bytes);

        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

        var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;                 // linear
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Point;

            // ★これが肝：NPOTをリサイズしない
            importer.npotScale = TextureImporterNPOTScale.None;

            // 念のため：最大サイズで潰さない（988は余裕だけど環境差対策）
            importer.maxTextureSize = 2048;

            // 可能なら無圧縮（座標テクスチャなので重要）
            importer.textureCompression = TextureImporterCompression.Uncompressed;

            importer.SaveAndReimport();
        }
    }


    [Serializable]
    private class VatMeta
    {
        public string clipName;
        public int fps;
        public float length;
        public int frameCount;
        public int vertexCount;
        public string texturePos;
        public string textureNrm;
        public string space;
    }

    private static string MakeSafeFileName(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.ToString();
    }

    private static string GetRelativePath(Transform root, Transform target)
    {
        // root から target までの "Child/GrandChild/..." パスを作る
        var sb = new System.Text.StringBuilder();
        Transform t = target;
        while (t != null && t != root)
        {
            if (sb.Length == 0) sb.Insert(0, t.name);
            else sb.Insert(0, t.name + "/");
            t = t.parent;
        }
        if (t != root) throw new Exception("Target is not a child of root.");
        return sb.ToString();
    }

    private static SkinnedMeshRenderer FindCorrespondingSMR(GameObject tempRoot, GameObject originalRoot, SkinnedMeshRenderer originalSmr)
    {
        if (!originalSmr) throw new Exception("Original SkinnedMeshRenderer is null.");

        var path = GetRelativePath(originalRoot.transform, originalSmr.transform);
        var tr = tempRoot.transform.Find(path);
        if (!tr) throw new Exception($"Corresponding transform not found in temp instance. path='{path}'");

        var smr = tr.GetComponent<SkinnedMeshRenderer>();
        if (!smr) throw new Exception($"Corresponding SkinnedMeshRenderer not found on '{path}'");

        return smr;
    }

}
