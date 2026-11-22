Shader "NeuroGrid/Cyberglove Armor"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.15, 0.17, 0.20, 1)
        _Sheen ("Sheen", Range(0, 1)) = 0.4
        _Gloss ("Gloss", Range(4, 64)) = 24
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        Pass
        {
            Name "Armor"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            HLSLPROGRAM
            #pragma vertex ArmorVertex
            #pragma fragment ArmorFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Sheen;
                half _Gloss;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ArmorVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 ArmorFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 normal = normalize(input.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half3 key = half3(-0.36, 0.8, -0.48);
                half3 halfway = SafeNormalize(view + key);
                half diffuse = 0.35 + 0.65 * saturate(dot(normal, key));
                half specular = pow(saturate(dot(normal, halfway)), _Gloss);
                half edge = 1 - saturate(dot(normal, view));
                half reflectedLight = _Sheen * (0.24 * specular + 0.065 * edge * edge);
                return half4(_BaseColor.rgb * diffuse + half3(0.66, 0.82, 1.0) * reflectedLight, 1);
            }
            ENDHLSL
        }
    }
}
