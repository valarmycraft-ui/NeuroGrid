// A picture or a plain colour.
Shader "NeuroGrid/Flat" {
  Properties {
    _MainTex ("Picture", 2D) = "white" {}
    _Tint ("Tint", Color) = (1, 1, 1, 1)
    _Test ("Depth test: 4 behind things, 8 always seen", Float) = 4
    _Fade ("Opacity", Float) = 1
  }
  SubShader {
    Tags { "Queue" = "Transparent+20" }
    Pass {
      ZWrite Off
      ZTest [_Test]
      Cull Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      // However the texture itself is set, its opposite edge must not show, and it stays sharp when seen from the side.
      Texture2D _MainTex;
      SamplerState sampler_trilinear_clamp_aniso8;
      float4 _Tint;
      float _Fade;
      struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.uv = uv;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float4 color = _MainTex.Sample(sampler_trilinear_clamp_aniso8, i.uv) * _Tint;
        color.a *= _Fade;
        return float4(color.rgb * color.a, color.a);
      }
      ENDHLSL
    }
  }
}
