// Dark glass behind a name in the world. _Size in heights of its letters.
Shader "NeuroGrid/Sign" {
  Properties {
    _Size ("Width and height", Vector) = (4, 1.4, 0, 0)
    _Tint ("Edge", Color) = (0.28, 0.87, 1, 1)
    _Test ("Depth test", Float) = 4
    _Fade ("Opacity", Float) = 1
    _Cover ("Opacity of the glass", Float) = 0.86
  }
  SubShader {
    Tags { "Queue" = "Transparent+20" "IgnoreProjector" = "True" }
    Pass {
      ZWrite Off
      ZTest [_Test]
      Cull Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float2 _Size;
      float4 _Tint;
      float _Fade, _Cover;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.at = vertex.xy * _Size;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float2 q = abs(i.at) - _Size * 0.5 + 0.16;
        float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.16;
        d = max(d, (abs(i.at.x + i.at.y) - (_Size.x + _Size.y) * 0.5 + 0.34) * 0.7071);
        float px = max(fwidth(i.at.x), fwidth(i.at.y));
        float inside = saturate(0.5 - d / px);
        float edge = Beam(abs(d + 0.03), 0.022, px);
        float3 color = DARK * 1.5 + _Tint.rgb * (edge * 0.55 + exp(d * 7) * 0.06);
        return float4(color, _Cover) * inside * _Fade;
      }
      ENDHLSL
    }
  }
}
