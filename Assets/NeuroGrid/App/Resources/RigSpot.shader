// Where a teleport leads: a ring with an arrow the way the user will look, or a cross where nobody can go.
Shader "NeuroGrid/RigSpot" {
  SubShader {
    Tags { "Queue" = "Transparent+98" }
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
      float stroke(float d, float width) { return 1 - smoothstep(width, width + fwidth(d) + 0.005, abs(d)); }
      float4 frag(v2f i) : SV_Target {
        float2 p = i.uv;
        float r = length(p);
        float ring = stroke(r - 0.8, 0.035) + 0.5 * stroke(r - 0.93, 0.012);
        // Two strokes that meet in front.
        float arrow = stroke((p.y - 0.42 + abs(p.x)) * 0.707, 0.05) * step(abs(p.x), 0.32);
        float cross = stroke((p.x - p.y) * 0.707, 0.05) + stroke((p.x + p.y) * 0.707, 0.05);
        float inside = lerp(arrow, saturate(cross) * step(r, 0.45), _Bad);
        float glow = 0.16 * (1 - smoothstep(0, 0.8, r));
        return float4(_Line.rgb, saturate(ring + inside + glow));
      }
      ENDHLSL
    }
  }
}
