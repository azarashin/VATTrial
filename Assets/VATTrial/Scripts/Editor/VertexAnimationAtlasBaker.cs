// Assets/Editor/VertexAnimationAtlasBaker.cs
// Bake multiple AnimationClips into ONE VAT atlas (stacked vertically).
// Output:
//  - vat_atlas_pos.exr (width=vertexCount, height=sum(frameCount per clip))
//  - vat_atlas_nrm.exr
//  - vat_atlas_meta.json (clips[] with startRow, frames, fps, length)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public class VertexAnimationAtlasBaker : EditorWindow
{
    [SerializeField] private GameObject targetRoot;
    [SerializeField] private SkinnedMeshRenderer skinnedMeshRenderer;
    [SerializeField] private AnimationClip[] clips;

    [SerializeField] private int sampleFps = 30;
    [SerializeField] private bool includeLastFrame = true;
    [SerializeField] private bool bakeInWorldSpace = false; // false recommended (root local)
    [SerializeField] private bool validateVertexCount = true;

    [SerializeField] private DefaultAsset outputFolder;
    [SerializeField] private string atlasBaseName = "vat_atlas";

    [MenuItem("Tools/VAT/Vertex Animation Atlas Baker")]
    public static void Open()
    {
        var w = GetWindow<VertexAnimationAtlasBaker>("VAT Atlas Baker");
        w.minSize = new Vector2(560, 380);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Target", EditorStyles.boldLabel);
        targetRoot = (GameObject)EditorGUILayout.ObjectField("Target Root", targetRoot, typeof(GameObject), true);

        using (new EditorGUI.DisabledScope(targetRoot == null))
        {
            if (GUILayout.Button("Auto Find SkinnedMeshRenderer"))
                skinnedMeshRenderer = targetRoot ? targetRoot.GetComponentInChildren<SkinnedMeshRenderer>() : null;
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
        includeLastFrame = EditorGUILayout.ToggleLeft("Include Last Frame (t=length)", includeLastFrame);
        bakeInWorldSpace = EditorGUILayout.ToggleLeft("Bake In World Space (OFF = Root Local)", bakeInWorldSpace);
        validateVertexCount = EditorGUILayout.ToggleLeft("Validate Vertex Count", validateVertexCount);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
        outputFolder = (DefaultAsset)EditorGUILayout.ObjectField("Output Folder", outputFolder, typeof(DefaultAsset), false);
        atlasBaseName = EditorGUILayout.TextField("Atlas Base Name", atlasBaseName);

        EditorGUILayout.Space(12);
        using (new EditorGUI.DisabledScope(!CanBake()))
        {
            if (GUILayout.Button("Bake VAT Atlas", GUILayout.Height(36)))
                BakeAtlas();
        }

        EditorGUILayout.HelpBox(
            "Atlas = stack clips vertically.\n" +
            "Shader will use clipStartRow + frame to select the correct row.\n",
            MessageType.Info
        );
    }

    private bool CanBake()
    {
        if (!targetRoot) return false;
        if (!skinnedMeshRenderer) return false;
        if (clips == null || clips.Length == 0 || clips.Any(c => c == null)) return false;
        if (!outputFolder) return false;
        if (sampleFps <= 0) return false;
        return true;
    }

    private void BakeAtlas()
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
            var smr = temp.GetComponentInChildren<SkinnedMeshRenderer>();
            if (!smr) throw new Exception("Temp instance has no SkinnedMeshRenderer.");

            var bakedMesh = new Mesh { name = "VAT_Atlas_TempMesh" };
            smr.BakeMesh(bakedMesh);
            int vertexCount = bakedMesh.vertexCount;
            if (vertexCount <= 0) throw new Exception("Baked mesh has 0 vertices.");

            // Compute frame count per clip and atlas height
            var clipInfos = new List<ClipInfo>();
            int totalFrames = 0;

            foreach (var clip in clips)
            {
                float len = Mathf.Max(clip.length, 0.0001f);
                int frames = Mathf.CeilToInt(len * sampleFps) + (includeLastFrame ? 1 : 0);
                frames = Mathf.Max(frames, 1);

                clipInfos.Add(new ClipInfo
                {
                    name = clip.name,
                    clip = clip,
                    length = len,
                    fps = sampleFps,
                    startRow = totalFrames,
                    frames = frames
                });
                totalFrames += frames;
            }

            var posTex = new Texture2D(vertexCount, totalFrames, TextureFormat.RGBAHalf, false, true);
            var nrmTex = new Texture2D(vertexCount, totalFrames, TextureFormat.RGBAHalf, false, true);
            posTex.wrapMode = TextureWrapMode.Clamp;
            nrmTex.wrapMode = TextureWrapMode.Clamp;
            posTex.filterMode = FilterMode.Point;
            nrmTex.filterMode = FilterMode.Point;

            var posRow = new Color[vertexCount];
            var nrmRow = new Color[vertexCount];

            Transform rootTr = temp.transform;
            Matrix4x4 worldToRoot = rootTr.worldToLocalMatrix;

            AnimationMode.StartAnimationMode();

            // Validate baseline vertex count (optional)
            int expected = validateVertexCount ? vertexCount : -1;

            int writtenRow = 0;

            for (int ci = 0; ci < clipInfos.Count; ci++)
            {
                var info = clipInfos[ci];

                for (int f = 0; f < info.frames; f++)
                {
                    float t = (info.frames == 1) ? 0f :
                              ((float)f / (includeLastFrame ? (info.frames - 1) : info.frames)) * info.length;
                    t = Mathf.Clamp(t, 0f, info.length);

                    AnimationMode.SampleAnimationClip(temp, info.clip, t);
                    smr.BakeMesh(bakedMesh);

                    if (expected >= 0 && bakedMesh.vertexCount != expected)
                        throw new Exception($"VertexCount changed in {info.name} at frame {f}.");

                    var vtx = bakedMesh.vertices;
                    var nrm = bakedMesh.normals;
                    if (nrm == null || nrm.Length != vertexCount)
                    {
                        bakedMesh.RecalculateNormals();
                        nrm = bakedMesh.normals;
                    }

                    for (int i = 0; i < vertexCount; i++)
                    {
                        Vector3 p = vtx[i];
                        Vector3 n = nrm[i];

                        if (bakeInWorldSpace)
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

                    int row = info.startRow + f;
                    posTex.SetPixels(0, row, vertexCount, 1, posRow);
                    nrmTex.SetPixels(0, row, vertexCount, 1, nrmRow);

                    writtenRow++;
                }

                EditorUtility.DisplayProgressBar(
                    "VAT Atlas Baking",
                    $"{info.name} ({ci + 1}/{clipInfos.Count})",
                    (float)writtenRow / Mathf.Max(1, totalFrames)
                );
            }

            posTex.Apply(false, false);
            nrmTex.Apply(false, false);

            // Save EXR
            string safeBase = MakeSafeFileName(atlasBaseName);
            string posPath = Path.Combine(outPath, $"{safeBase}_pos.exr").Replace("\\", "/");
            string nrmPath = Path.Combine(outPath, $"{safeBase}_nrm.exr").Replace("\\", "/");
            string metaPath = Path.Combine(outPath, $"{safeBase}_meta.json").Replace("\\", "/");

            WriteEXR(posPath, posTex);
            WriteEXR(nrmPath, nrmTex);

            // Meta
            var meta = new AtlasMeta
            {
                atlasName = atlasBaseName,
                vertexCount = vertexCount,
                atlasFrameCount = totalFrames,
                space = bakeInWorldSpace ? "world" : "root_local",
                clips = clipInfos.Select(ci => new AtlasClip
                {
                    name = ci.name,
                    startRow = ci.startRow,
                    frames = ci.frames,
                    fps = ci.fps,
                    length = ci.length
                }).ToArray(),
                texturePos = Path.GetFileName(posPath),
                textureNrm = Path.GetFileName(nrmPath)
            };

            File.WriteAllText(metaPath, JsonUtility.ToJson(meta, true), Encoding.UTF8);

            Debug.Log($"[VAT Atlas] Saved:\n{posPath}\n{nrmPath}\n{metaPath}");

            // Cleanup
            DestroyImmediate(posTex);
            DestroyImmediate(nrmTex);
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
            if (temp) DestroyImmediate(temp);
            AssetDatabase.Refresh();
        }
    }

    private static GameObject InstantiateForBaking(GameObject src)
    {
        var go = GameObject.Instantiate(src);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        return go;
    }

    private static void WriteEXR(string assetPath, Texture2D tex)
    {
        var bytes = tex.EncodeToEXR(Texture2D.EXRFlags.OutputAsFloat);
        File.WriteAllBytes(assetPath, bytes);
        AssetDatabase.ImportAsset(assetPath);

        var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
        }
    }

    private static string MakeSafeFileName(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.ToString();
    }

    [Serializable]
    private class AtlasMeta
    {
        public string atlasName;
        public int vertexCount;
        public int atlasFrameCount;
        public string space;
        public string texturePos;
        public string textureNrm;
        public AtlasClip[] clips;
    }

    [Serializable]
    private class AtlasClip
    {
        public string name;
        public int startRow;
        public int frames;
        public int fps;
        public float length;
    }

    private class ClipInfo
    {
        public string name;
        public AnimationClip clip;
        public float length;
        public int fps;
        public int startRow;
        public int frames;
    }
}