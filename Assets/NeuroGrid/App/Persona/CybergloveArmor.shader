// Dark metal under a light that always comes from above, so that the gloves look the same in every room.
Shader "NeuroGrid/Cyberglove Armor" {
  Properties {
    _BaseColor ("Base Color", Color) = (0.15, 0.17, 0.20, 1)
    _Sheen ("Sheen", Range(0, 1)) = 0.4
    _Gloss ("Gloss", Range(4, 64)) = 24
    // Always, or Equal to be drawn only over boards. See Look.Over.
    [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
  }
  SubShader {
    Tags { "RenderType" = "Opaque" }
    Pass {
      Stencil {
        Ref 1
        Comp [_StencilComp]
      }
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #pragma multi_compile_instancing
      #include "UnityCG.cginc"
      half4 _BaseColor;
      half _Sheen, _Gloss;
      struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
      struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; half3 normal : TEXCOORD1; };
      v2f vert(appdata v) {
        v2f o;
        UNITY_SETUP_INSTANCE_ID(v);
        o.pos = UnityObjectToClipPos(v.vertex);
        o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
        o.normal = UnityObjectToWorldNormal(v.normal);
        return o;
      }
      half4 frag(v2f i) : SV_Target {
        half3 normal = normalize(i.normal);
        half3 view = normalize(_WorldSpaceCameraPos - i.world);
        half3 key = half3(-0.36, 0.8, -0.48);
        half diffuse = 0.35 + 0.65 * saturate(dot(normal, key));
        half specular = pow(saturate(dot(normal, normalize(view + key))), _Gloss);
        half edge = 1 - saturate(dot(normal, view));
        half shine = _Sheen * (0.24 * specular + 0.065 * edge * edge);
        return half4(_BaseColor.rgb * diffuse + half3(0.66, 0.82, 1) * shine, 1);
      }
      ENDHLSL
    }
  }
}
