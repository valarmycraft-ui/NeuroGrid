// The seal of a gate: the symbol of a drive in a ring of marks that shows how full it is. On Shapes.Board, looking along its -z.
Shader "NeuroGrid/HubRing" {
  Properties {
    _Tint ("Kind of drive", Color) = (0.28, 0.87, 1, 1)
    _Ink ("Used space", Color) = (1, 0.76, 0.4, 1)
    _Used ("Share that is used, below 0 if unknown", Float) = -1
    _Icon ("Symbol", Float) = 0
    _Hot ("Pointed at", Range(0, 1)) = 0
    _Meant ("The one the user means", Range(0, 1)) = 0
    _Dim ("Cannot be entered", Range(0, 1)) = 0
    _Fade ("Opacity", Range(0, 1)) = 1
  }
  SubShader {
    Tags { "Queue" = "Transparent-5" }
    Pass {
      Cull Off
      ZWrite Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Tint, _Ink;
      float _Used, _Icon, _Hot, _Meant, _Dim, _Fade;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; float3 world : TEXCOORD1; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        o.at = vertex.xy * 2;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float2 p = i.at;
        float r = length(p), px = length(fwidth(p)) * 0.6;
        float around = frac(atan2(p.x, p.y) / 6.2831853 + 1);
        float breath = 0.75 + 0.25 * sin(_NgTime * _NgLife * 3);
        float3 tint = _Tint.rgb * (1 - 0.6 * _Dim);
        // Dark glass, so that the light of the corridor does not swallow the symbol.
        float alpha = 0.80 * saturate((0.80 - r) / px + 0.5);
        float3 color = tint * 0.030 * alpha + tint * exp(-abs(r - 0.60) * 9) * 0.05 * alpha;

        // 48 marks, from the top clockwise.
        const float MARKS = 48;
        float mark = around * MARKS;
        float gap = (0.5 - abs(frac(mark) - 0.5)) / MARKS * 6.2831853 * r;
        float body = saturate((0.060 - abs(r - 0.70)) / px + 0.5) * saturate((gap - 0.012) / px + 0.5);
        float share = (floor(mark) + 0.5) / MARKS;
        float full = _Used < 0 ? 0 : step(share, _Used);
        float3 rest = tint * (_Used < 0 ? 0.16 * step(0.5, frac(floor(mark) * 0.25)) : 0.17);
        color += body * lerp(rest, _Ink.rgb * (0.85 + 0.5 * _Meant), full);
        // Two thin circles, and an outer one that only the chosen gate has, with four arrows that point inwards.
        color += tint * (Beam(abs(r - 0.60), 0.006, px) * 0.8 + Beam(abs(r - 0.795), 0.007, px) * (0.7 + _Hot));
        float quarter = abs(frac(around * 4 + 0.5) - 0.5) / 4 * 6.2831853 * r;
        float arrow = saturate((0.02 + (r - 0.85) * 0.6 - quarter) / px + 0.5) * saturate((r - 0.85) / px + 0.5) * saturate((0.935 - r) / px + 0.5);
        float dashes = saturate((0.5 - abs(frac(around * 72) - 0.5) - 0.12) * 6.2831853 * r / 72 / px + 0.5);
        float3 light = lerp(_Tint.rgb, 1, 0.35);
        color += light * _Meant * breath * (Beam(abs(r - 0.965), 0.012, px) * dashes + arrow);
        color += _Tint.rgb * _Hot * exp(-abs(r - 0.80) * 14) * 0.18;

        float2 uv = p / 0.86 + 0.5;
        float2 ink = IconInk(_Icon, uv, 0.1, px / 0.86);
        color += (ink.x * lerp(_Ink.rgb, 1, 0.25 + 0.4 * _Hot) + ink.y * _Ink.rgb * 0.22) * (1 - 0.55 * _Dim);
        alpha = saturate(alpha + body * 0.4);
        float edge = saturate((1 - r) / px);
        return float4(color * _Fade * edge, alpha * _Fade * edge);
      }
      ENDHLSL
    }
  }
}
