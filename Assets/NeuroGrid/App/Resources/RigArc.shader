// The arc of a teleport. Broken into short dashes where nobody can go, so that not only the colour tells it.
Shader "NeuroGrid/RigArc" {
  SubShader {
    Tags { "Queue" = "Transparent+99" }
    Pass {
      ZWrite Off
      Cull Off
      Blend SrcAlpha OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float4 _Line;
      float _Bad;
      struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.uv = uv;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float side = 1 - smoothstep(0.35, 1, abs(i.uv.x));
        float dash = lerp(0.75, step(0.5, frac(i.uv.y * 24)), _Bad);
        float start = smoothstep(0, 0.12, i.uv.y);
        return float4(_Line.rgb, side * dash * start);
      }
      ENDHLSL
    }
  }
}
