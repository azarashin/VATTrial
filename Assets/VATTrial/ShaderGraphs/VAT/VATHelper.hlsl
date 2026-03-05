
// Vertex function for rigid VAT
void SimpleVAT_float(
    float2 uv1, // .x に頂点インデックスが入っている
    Texture2D positionMap,
    Texture2D normalMap,
    float totalFrame,
    float currentFrame,
    out float3 outPosition,
    out float3 outNormal
)
{
    int3 tsp = int3(uv1.x, currentFrame, 0);
    float4 p = positionMap.Load(tsp);
    float4 n = normalMap.Load(tsp);

    // Output
    outPosition = p.xyz;
    outNormal = n.xyz;
}
