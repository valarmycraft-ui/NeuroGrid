// Rings of light in the vault above the hub. On Shapes.Plate, seen from below.
Shader "NeuroGrid/HubHalo" {
  SubShader {
    Tags { "Queue" = "Transparent-30" }
    Pass {
      Cull Off
      ZWrite Off
      Blend One One
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.at = vertex.xz * 2;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float r = length(i.at), px = length(fwidth(i.at)) * 0.7;
        float around = atan2(i.at.x, i.at.y) / 6.2831853;
        float time = _NgTime * _NgLife;
        float3 color = 0;
        // Each ring has other marks. They turn so slowly that it is only noticed when one looks for it.
        [unroll] for (int k = 0; k < 5; k++) {
          float at = 0.96 - k * 0.165, way = k % 2 == 0 ? 1 : -1;
          float turn = frac(around + way * time * (0.0015 + 0.0008 * k) + 1);
          float count = 24 + (k * 37) % 48;
          float cell = turn * count;
          float seed = Hash(floor(cell) + k * 61);
          float gap = (0.5 - abs(frac(cell) - 0.5)) / count * 6.2831853 * r;
          float bar = saturate((0.018 - abs(r - at)) / px + 0.5) * saturate((gap - 0.008) / px + 0.5) * step(0.35, seed);
          float3 tone = k % 3 == 0 ? VIOLET : k % 3 == 1 ? CYAN : GOLD * 0.8;
          color += tone * (bar * (0.10 + 0.30 * seed) + Beam(abs(r - at - 0.035), 0.0025, px) * 0.55 + Beam(abs(r - at + 0.035), 0.0015, px) * 0.35 + exp(-abs(r - at) * 34) * 0.03);
        }
        float rib = abs(frac(around * 14 + 0.5) - 0.5) / 14 * 6.2831853 * r;
        color += VIOLET * Beam(rib, 0.003, px) * 0.28 * smoothstep(0.2, 0.5, r);
        return float4(color * smoothstep(1, 0.985, r) * 0.8, 0);
      }
      ENDHLSL
    }
  }
}
