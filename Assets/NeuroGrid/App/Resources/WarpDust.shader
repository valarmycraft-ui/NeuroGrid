// Small bits that come off where the world dissolves, hang in the chamber as fixed points, and settle where the next one appears.
// Every corner knows its bit: POSITION the corner from -0.5 to 0.5, TEXCOORD0 four random numbers.
Shader "NeuroGrid/WarpDust" {
  Properties {
    _Tint ("Colour of the target", Color) = (1, 0.76, 0.4, 1)
    _Stream ("How lively it is", Range(0, 1)) = 0.5
    _Clock ("Seconds", Float) = 0
  }
  SubShader {
    Tags { "Queue" = "Geometry+502" }
    Pass {
      Cull Back
      ZWrite Off
      ZTest Always
      Blend One One
      Stencil { Ref 2 ReadMask 2 Comp Equal }
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "Warp.hlsl"
      float4 _Tint;
      float _Stream, _Clock;
      struct v2f { float4 pos : SV_POSITION; nointerpolation float3 color : TEXCOORD0; float3 face : TEXCOORD1; };
      v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float4 seed : TEXCOORD0) {
        v2f o;
        float angle = seed.x * 6.2831853, r = 1.9 + 4.2 * sqrt(seed.y), high = 0.1 + 3.6 * seed.z * seed.z;
        float3 at = float3(sin(angle) * r, high, cos(angle) * r);
        float age = AgeOf(Turn(at, seed.w));
        // They leave their place a little upwards, and most of them are used up on the way.
        float stays = step(0.62, seed.w);
        at.y += (0.12 + 0.35 * _Stream) * age * (0.4 + seed.w) + sin(_Clock * 0.7 + seed.x * 40) * 0.02;
        float share = saturate(age * 6) * lerp(1 - smoothstep(0.55, 1, age), 1, stays) * step(seed.y, 0.25 + 0.75 * _Stream);
        float size = (0.012 + 0.03 * seed.w * seed.w) * share;
        float turn = seed.x * 50 + age * 1.5;
        float s, c;
        sincos(turn, s, c);
        float3 p = vertex.xyz * size;
        p.xz = float2(p.x * c - p.z * s, p.x * s + p.z * c);
        o.pos = mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(at + p, 1)));
        if (share <= 0) o.pos = 0;
        float3 tone = seed.z < 0.55 ? CYAN : seed.z < 0.8 ? VIOLET : _Tint.rgb;
        o.color = tone * (normal.y > 0.5 ? 0.9 : abs(normal.x) > 0.5 ? 0.35 : 0.55) * lerp(1, 0.55, stays * age);
        o.face = vertex.xyz;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        // Brighter at the edges, like everything here.
        float3 a = abs(i.face) * 2;
        float edge = max(min(max(a.x, a.y), a.z), min(max(a.x, a.z), a.y));
        return float4(i.color * (0.35 + 0.65 * smoothstep(0.6, 0.95, edge)), 1);
      }
      ENDHLSL
    }
  }
}
