// The surface of a portal, for Shapes.Opening: a corridor of arches behind each other that is not there. Has to look along its -z.
Shader "NeuroGrid/Portal" {
  Properties {
    _Tint ("Colour of its end", Color) = (1, 0.76, 0.4, 1)
    _Size ("Width and height of the opening", Vector) = (1.6, 2.6, 0, 0)
    _Open ("0 closed, 1 open", Range(0, 1)) = 1
    _Glow ("Light", Float) = 1
  }
  SubShader {
    Tags { "Queue" = "Geometry+10" "RenderType" = "Opaque" }
    Pass {
      Cull Off
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Tint;
      float2 _Size;
      float _Open, _Glow;
      struct v2f { float4 pos : SV_POSITION; float3 local : TEXCOORD0; nointerpolation float3 eye : TEXCOORD1; float3 world : TEXCOORD2; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.local = vertex.xyz;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float3 way = i.local - i.eye;
        float2 slope = way.xy / max(abs(way.z), 0.05);
        float w = _Size.x * 0.5;
        float foot = _Size.y - min(_Size.x * 0.9, _Size.y * 0.6);
        float px0 = max(fwidth(i.local.x) + fwidth(i.local.y), 1e-4);
        float3 color = 0;
        float3 end = _Tint.rgb;
        const int COUNT = 11;
        const float SPACE = 0.5, GROW = 1.27;
        bool through = true;
        float z = 0;
        // Everything turns slowly brighter and darker, a wave that runs towards the end.
        [loop] for (int k = 0; k < COUNT; k++) {
          // The farther, the wider apart, so that the end is far away without more arches.
          float before = z;
          z = 0.2 + SPACE * (pow(GROW, k) - 1) / (GROW - 1);
          float2 p = i.local.xy + slope * z;
          float o = Pointed(p, w * 0.94, foot);
          float px = px0 * (1 + z / max(abs(way.z), 0.3));
          float deep = k / (float)(COUNT - 1);
          float3 tone = lerp((uint)k % 2 == 1 ? VIOLET : lerp(CYAN, VIOLET, 0.35), end, deep * deep);
          float wave = 0.8 + 0.2 * sin(_NgTime * _NgLife * 1.6 - k * 0.9);
          float fade = exp(-k * 0.13) * wave;
          if (o > 0.02 || p.y < 0) {
            // A wall, or the ground, between this arch and the one before.
            float2 q = i.local.xy + slope * (z + before) * 0.5;
            if (p.y < 0) {
              // The ground mirrors the end of the corridor.
              float along = i.local.y / max(-slope.y, 1e-3);
              float x = i.local.x + slope.x * along;
              float2 tile = abs(frac(float2(x, along) / 0.31) - 0.5);
              color += end * exp(-abs(x) * 3 / w) * 0.18 * saturate(along / 14) + tone * 0.02;
              color += tone * Beam(0.5 - max(tile.x, tile.y), 0.012, px * 3) * 0.10 * fade;
            } else color += tone * (0.03 + 0.10 * exp(-max(o, 0) * 9)) * fade;
            through = false;
            break;
          }
          float thin = Beam(abs(o + 0.02), 0.009, px) + 0.35 * Beam(abs(o + 0.075), 0.004, px);
          float halo = exp(-abs(o + 0.02) * 16) * 0.10;
          color += tone * (thin * 0.62 + halo) * fade;
          // Capitals where the arches begin.
          color += tone * Beam(abs(p.y - foot), 0.007, px) * step(-0.13 * w, o) * 0.4 * fade;
        }
        if (through) {
          float2 p = i.local.xy + slope * z;
          color += lerp(end, 1, 0.35) * (0.55 + 0.5 * exp(-length(p - float2(0, foot * 0.55)) * 1.6));
        }
        // Closed it is a dark mirror with a trace of light.
        float edge = -Pointed(i.local.xy, w, foot);
        color = lerp(DARK * 2 + _Tint.rgb * exp(-edge * 9) * 0.05, color, _Open);
        color += _Tint.rgb * exp(-edge * 24) * 0.25;
        // Where many arches come together it must not turn white.
        return float4(Fog(1 - exp(-color * _Glow * 1.25), i.world), 1);
      }
      ENDHLSL
    }
  }
}
