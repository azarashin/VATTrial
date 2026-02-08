using UnityEngine;

[DisallowMultipleComponent]
public class VatInstancePlayer : MonoBehaviour
{
    [Header("Renderer")]
    public Renderer targetRenderer;
    public int materialIndex = 0;

    [Header("VAT Textures")]
    public Texture2D posTex;
    public Texture2D nrmTex;

    [Header("Clip (Atlas)")]
    public int clipStartRow = 0;
    public int clipFrames = 1;
    public float fps = 30f;

    [Header("Playback")]
    public float speed = 1f;
    public bool loop = true;
    public float timeOffsetSeconds = 0f;
    public bool useUnscaledTime = false;

    [Header("Auto Setup")]
    public bool autoSetCountsFromTextures = true;   // ★追加：テクスチャから自動で幅/高さを設定
    public bool autoValidateMeshVertexCount = true; // ★追加：Mesh頂点数とVAT幅の一致チェック

    MaterialPropertyBlock _mpb;
    float _t;

    static readonly int ID_PosTex = Shader.PropertyToID("_PosTex");
    static readonly int ID_NrmTex = Shader.PropertyToID("_NrmTex");
    static readonly int ID_VtxCount = Shader.PropertyToID("_VatVertexCount");
    static readonly int ID_AtlasFrames = Shader.PropertyToID("_VatAtlasFrameCount");
    static readonly int ID_ClipStart = Shader.PropertyToID("_VatClipStart");
    static readonly int ID_ClipFrames = Shader.PropertyToID("_VatClipFrames");
    static readonly int ID_Frame = Shader.PropertyToID("_VatFrame");

    void Reset() => targetRenderer = GetComponent<Renderer>();

    void Awake()
    {
        if (!targetRenderer) targetRenderer = GetComponent<Renderer>();
        _mpb = new MaterialPropertyBlock();
        _t = 0f;
    }

    void OnEnable()
    {
        ApplyStaticPropsAndValidate();
    }

    void ApplyStaticPropsAndValidate()
    {
        if (!targetRenderer) return;
        if (_mpb == null) _mpb = new MaterialPropertyBlock();

        targetRenderer.GetPropertyBlock(_mpb, materialIndex);

        if (posTex) _mpb.SetTexture(ID_PosTex, posTex);
        if (nrmTex) _mpb.SetTexture(ID_NrmTex, nrmTex);

        // ★ここが肝：幅/高さはテクスチャから自動取得
        int vatWidth = 0;
        int vatHeight = 0;
        if (autoSetCountsFromTextures && posTex)
        {
            vatWidth = posTex.width;
            vatHeight = posTex.height;
            _mpb.SetFloat(ID_VtxCount, vatWidth);
            _mpb.SetFloat(ID_AtlasFrames, vatHeight);
        }

        // Clip params
        int frames = Mathf.Max(1, clipFrames);
        _mpb.SetFloat(ID_ClipStart, clipStartRow);
        _mpb.SetFloat(ID_ClipFrames, frames);

        // 初期フレーム
        _mpb.SetFloat(ID_Frame, 0f);

        targetRenderer.SetPropertyBlock(_mpb, materialIndex);

        // ★一致チェック（潰れ問題の最短検出）
        if (autoValidateMeshVertexCount && vatWidth > 0)
        {
            int meshVtx = TryGetMeshVertexCount(targetRenderer);
            if (meshVtx > 0 && meshVtx != vatWidth)
            {
                Debug.LogError(
                    $"[VAT] VertexCount mismatch! Mesh vertexCount={meshVtx}, VAT width(posTex.width)={vatWidth}\n" +
                    $"→ MeshFilterに割り当てたMeshが違う可能性が高いです。Bakerが出力した BakeMesh(0) のMeshAssetを使ってください。",
                    this
                );
            }
        }

        // atlasHeightの妥当性チェック
        if (posTex && vatHeight <= 1)
        {
            Debug.LogWarning($"[VAT] posTex.height={vatHeight}. AtlasFrameCountが1だと全頂点が同じ行を読むので潰れます。", this);
        }
    }

    void Update()
    {
        if (!targetRenderer || !posTex) return;

        float dt = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        _t += dt * speed;

        int frames = Mathf.Max(1, clipFrames);
        float duration = frames / Mathf.Max(1e-6f, fps);

        float t = _t + timeOffsetSeconds;

        if (loop)
            t = t - Mathf.Floor(t / duration) * duration;
        else
            t = Mathf.Clamp(t, 0f, Mathf.Max(0f, duration - (1f / fps)));

        float frame = Mathf.Clamp(t * fps, 0f, frames - 1f);

        targetRenderer.GetPropertyBlock(_mpb, materialIndex);
        _mpb.SetFloat(ID_ClipStart, clipStartRow);
        _mpb.SetFloat(ID_ClipFrames, frames);
        _mpb.SetFloat(ID_Frame, frame);

        // ★毎フレームは不要だが、autoSetCountsがONなら念のため維持
        if (autoSetCountsFromTextures && posTex)
        {
            _mpb.SetFloat(ID_VtxCount, posTex.width);
            _mpb.SetFloat(ID_AtlasFrames, posTex.height);
        }

        targetRenderer.SetPropertyBlock(_mpb, materialIndex);
    }

    static int TryGetMeshVertexCount(Renderer r)
    {
        // MeshRenderer + MeshFilter
        if (r is MeshRenderer)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf && mf.sharedMesh) return mf.sharedMesh.vertexCount;
        }

        // SkinnedMeshRenderer（VAT再生では通常使わないが念のため）
        var smr = r as SkinnedMeshRenderer;
        if (smr && smr.sharedMesh) return smr.sharedMesh.vertexCount;

        return -1;
    }
}
