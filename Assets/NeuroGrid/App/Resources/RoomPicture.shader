// The pictures on file cards, just in front of the glass. Must match RoomPictures.cs, and moves as Card.shader does.
Shader "NeuroGrid/RoomPicture" {
  SubShader {
    Tags { "Queue" = "Geometry-9" "RenderType" = "Opaque" }
    Pass {
      Cull Back
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      struct Shown {
        float3 at; float place;
        float4 turn;
        float2 size, share;
        float2 card; float near, fade;
        float chosen, sign, dim, deep;
      };
      StructuredBuffer<Shown> _Cards;
      UNITY_DECLARE_TEX2DARRAY(_Pictures);
      struct v2f {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
        float2 at : TEXCOORD1;
        float3 world : TEXCOORD2;
        nointerpolation uint index : TEXCOORD3;
      };
      float3 Rotate(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }
      v2f vert(float4 vertex : POSITION, uint instance : SV_InstanceID) {
        Shown s = _Cards[instance];
        v2f o;
        float3 p = float3(vertex.xy * s.size + float2(0, s.card.y * 0.45), 0);
        o.at = p.xy;
        o.uv = vertex.xy + 0.5;
        p.xy = (p.xy - float2(0, s.card.y * 0.5)) * (1 + 0.06 * s.near) + float2(0, s.card.y * 0.5);
        p.z = -s.deep * 0.5 - 0.0015 - s.near * 0.022;
        o.world = s.at + Rotate(s.turn, p);
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        o.index = instance;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        Shown s = _Cards[i.index];
        // The signs of the card stay visible: selected above left, what is going to happen to it below right.
        float r = 0.17 * min(s.card.x, s.card.y);
        float2 a = abs(i.at - float2(-s.card.x * 0.5 + r * 1.15, s.card.y - r * 1.15)), b = abs(i.at - float2(s.card.x * 0.5 - r * 1.15, r * 1.15));
        if (s.chosen > 0.5 && max(max(a.x, a.y), (a.x + a.y) * 0.7071) < r || s.sign > 0.5 && max(max(b.x, b.y), (b.x + b.y) * 0.7071) < r) discard;
        float4 seen = UNITY_SAMPLE_TEX2DARRAY(_Pictures, float3(float2(i.uv.x, 1 - i.uv.y) * s.share, s.place));
        float3 color = lerp(DARK * 3, seen.rgb, seen.a) * (0.62 + 0.3 * s.near) * s.fade * s.dim;
        // A thin line around it, in gold or in the colour of what is selected.
        float2 d = (0.5 - abs(i.uv - 0.5)) * s.size;
        float edge = min(d.x, d.y);
        color += lerp(GOLD, CYAN, s.chosen) * Beam(edge, 0.0016, max(fwidth(edge), 1e-5)) * 0.5 * s.dim;
        return float4(Fog(color, i.world), 1);
      }
      ENDHLSL
    }
  }
}
