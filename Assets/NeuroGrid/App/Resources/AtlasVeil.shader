// Dark glass behind the map, so that its names do not mix with those of the room. It is drawn before everything else that is see-through and
// writes its depth, so that nothing behind it is drawn over it. _Size in metres.
Shader "NeuroGrid/AtlasVeil" {
  Properties {
    _Size ("Width and height", Vector) = (1, 1, 0, 0)
    _Tint ("Edge", Color) = (0.64, 0.42, 1, 1)
  }
  SubShader {
    Tags { "Queue" = "Transparent-40" "IgnoreProjector" = "True" }
    Pass {
      ZWrite On
      Cull Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float2 _Size;
      float4 _Tint;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.at = vertex.xy * _Size;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float2 q = abs(i.at) - _Size * 0.5 + 0.03;
        float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.03;
        clip(-d);
        float px = max(fwidth(i.at.x), fwidth(i.at.y));
        float edge = Beam(abs(d + 0.002), 0.0012, px);
        return float4(DARK * 0.8 + _Tint.rgb * (edge * 0.4 + exp(d * 60) * 0.03), 0.93);
      }
      ENDHLSL
    }
  }
}
