Shader "VAT/URP Unlit VAT"
{
    Properties
    {
        _BaseMap("Base Map", 2D) = "white" {}
        _BaseColor("Base Color", Color) = (1,1,1,1)

        _PosTex("VAT Position (EXR)", 2D) = "black" {}
        _NrmTex("VAT Normal (EXR)", 2D) = "black" {}

        _VatVertexCount("VAT Vertex Count", Float) = 1
        _VatAtlasFrameCount("VAT Atlas Frame Count (Height)", Float) = 1

        // Default values (material-level), used when GPU instancing is NOT enabled
        _VatClipStartDefault("VAT Clip Start Row (Default)", Float) = 0
        _VatClipFramesDefault("VAT Clip Frames (Default)", Float) = 1
        _VatFrameDefault("VAT Frame (Default)", Float) = 0

        _NormalStrength("Normal Strength", Range(0,1)) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);

            TEXTURE2D(_PosTex);         SAMPLER(sampler_PosTex);
            TEXTURE2D(_NrmTex);         SAMPLER(sampler_NrmTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _BaseMap_ST;

                float _VatVertexCount;
                float _VatAtlasFrameCount;

                // Defaults when instancing is off
                float _VatClipStartDefault;
                float _VatClipFramesDefault;
                float _VatFrameDefault;

                float _NormalStrength;
            CBUFFER_END

            // Per-instance overrides (these are the names MPB writes to)
            UNITY_INSTANCING_BUFFER_START(PerInstance)
                UNITY_DEFINE_INSTANCED_PROP(float, _VatClipStart)
                UNITY_DEFINE_INSTANCED_PROP(float, _VatClipFrames)
                UNITY_DEFINE_INSTANCED_PROP(float, _VatFrame)
            UNITY_INSTANCING_BUFFER_END(PerInstance)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                uint vertexID     : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float GetClipStart()
            {
                #ifdef UNITY_INSTANCING_ENABLED
                    return UNITY_ACCESS_INSTANCED_PROP(PerInstance, _VatClipStart);
                #else
                    return _VatClipStartDefault;
                #endif
            }

            float GetClipFrames()
            {
                #ifdef UNITY_INSTANCING_ENABLED
                    return UNITY_ACCESS_INSTANCED_PROP(PerInstance, _VatClipFrames);
                #else
                    return _VatClipFramesDefault;
                #endif
            }

            float GetFrame()
            {
                #ifdef UNITY_INSTANCING_ENABLED
                    return UNITY_ACCESS_INSTANCED_PROP(PerInstance, _VatFrame);
                #else
                    return _VatFrameDefault;
                #endif
            }

            float3 SampleVATPos(uint vid, float row)
            {
                float u = ((float)vid + 0.5) / max(_VatVertexCount, 1.0);
                float v = (row + 0.5) / max(_VatAtlasFrameCount, 1.0);
                float4 p = SAMPLE_TEXTURE2D_LOD(_PosTex, sampler_PosTex, float2(u, v), 0);
                return p.xyz;
            }

            float3 SampleVATNrm(uint vid, float row)
            {
                float u = ((float)vid + 0.5) / max(_VatVertexCount, 1.0);
                float v = (row + 0.5) / max(_VatAtlasFrameCount, 1.0);
                float4 n = SAMPLE_TEXTURE2D_LOD(_NrmTex, sampler_NrmTex, float2(u, v), 0);
                return n.xyz;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float clipStart  = GetClipStart();
                float clipFrames = GetClipFrames();
                float frame      = GetFrame();

                clipFrames = max(clipFrames, 1.0);
                frame = clamp(frame, 0.0, clipFrames - 1.0);

                float row = clipStart + frame;

                float3 posOS = SampleVATPos(IN.vertexID, row);
                float3 nrmOS = SampleVATNrm(IN.vertexID, row);

                // bakerÇ™root_localÇ≈èƒÇ¢ÇƒÇ¢ÇÈëOíÒÅFposOS/nrmOSÇÕObjectSpaceÇ∆ÇµÇƒàµÇ§
                VertexPositionInputs vp = GetVertexPositionInputs(float4(posOS, 1));
                OUT.positionCS = vp.positionCS;

                float3 nrmWS = TransformObjectToWorldNormal(nrmOS);
                OUT.normalWS = normalize(lerp(TransformObjectToWorldNormal(IN.normalOS), nrmWS, _NormalStrength));

                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;
                return albedo;
            }

            ENDHLSL
        }
    }
}