// The Matrix Warp: a chamber of data that takes the place of the world around the user, cell by cell, and gives way to the next one.
// It is drawn on a small ball around each eye, so that everything within reach stays: hands, boards, the DataBag. What is seen on it is
// calculated for a chamber that stands still in the room of the user, with its floor, horizon and pillars as fixed points.
Shader "NeuroGrid/Warp" {
  Properties {
    _Tint ("Colour of the target", Color) = (1, 0.76, 0.4, 1)
    _Gate ("Portal: width, height, distance", Vector) = (1.5, 2.65, 4, 0)
    _Door ("How far the portal has risen", Range(0, 1)) = 1
    _Close ("How much of the old world is gone", Range(0, 1)) = 1
    _Reveal ("How much of the new world is there", Range(0, 1)) = 0
    _Calm ("1: only a soft cross-fade", Float) = 0
    _Stream ("How lively it is", Range(0, 1)) = 0.5
    _Clock ("Seconds", Float) = 0
  }
  SubShader {
    Tags { "Queue" = "Geometry+501" }
    // The world as it looks without the chamber. It breaks up into pieces of this.
    GrabPass { "_WarpWorld" }
    Pass {
      Cull Off
      ZTest LEqual
      ZWrite On
      // For WarpDust.shader, which must stay behind hands. Boards use another bit.
      Stencil { Ref 2 WriteMask 2 Pass Replace }
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "Warp.hlsl"
      sampler2D _WarpWorld;
      float4 _Tint;
      float _Door, _Calm, _Stream, _Clock;
      static const float NEAR = 1.2;

      struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float4 screen : TEXCOORD1; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.world = _WorldSpaceCameraPos + vertex.xyz * NEAR;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        o.screen = ComputeGrabScreenPos(o.pos);
        return o;
      }

      float3 WorldAt(float3 local, float2 otherwise) {
        float4 clip = mul(UNITY_MATRIX_VP, mul(unity_ObjectToWorld, float4(local, 1)));
        float4 screen = ComputeGrabScreenPos(clip);
        float2 uv = screen.xy / screen.w;
        // Cells at the edge of the picture have their middle outside of it.
        if (clip.w <= 0.01 || any(uv < 0.002) || any(uv > 0.998)) uv = otherwise;
        return tex2Dlod(_WarpWorld, float4(uv, 0, 0)).rgb;
      }

      // The same corridor as in Portal.shader. `at`: on the plane of the portal, `slope`: how the view goes on behind it.
      float3 Corridor(float2 at, float2 slope, float2 size, float px0) {
        float w = size.x * 0.5, foot = size.y - min(size.x * 0.9, size.y * 0.6);
        float3 color = 0, end = _Tint.rgb;
        bool through = true;
        float z = 0;
        [loop] for (int k = 0; k < 11; k++) {
          float before = z;
          z = 0.2 + 0.5 * (pow(1.27, k) - 1) / 0.27;
          float2 p = at + slope * z;
          float o = Pointed(p, w * 0.94, foot);
          float px = px0 * (1 + z * 0.25);
          float deep = k / 10.0;
          float3 tone = lerp((uint)k % 2 == 1 ? VIOLET : lerp(CYAN, VIOLET, 0.35), end, deep * deep);
          float fade = exp(-k * 0.13) * (0.8 + 0.2 * sin(_Clock * 1.6 - k * 0.9));
          if (o > 0.02 || p.y < 0) {
            if (p.y < 0) {
              float along = at.y / max(-slope.y, 1e-3);
              float x = at.x + slope.x * along;
              float2 tile = abs(frac(float2(x, along) / 0.31) - 0.5);
              color += end * exp(-abs(x) * 3 / w) * 0.18 * saturate(along / 14) + tone * 0.02;
              color += tone * Beam(0.5 - max(tile.x, tile.y), 0.012, px * 3) * 0.10 * fade;
            } else color += tone * (0.03 + 0.10 * exp(-max(o, 0) * 9)) * fade;
            through = false;
            break;
          }
          color += tone * (Beam(abs(o + 0.02), 0.009, px) * 0.62 + Beam(abs(o + 0.075), 0.004, px) * 0.22 + exp(-abs(o + 0.02) * 16) * 0.10) * fade;
        }
        if (through) color += lerp(end, 1, 0.35) * (0.55 + 0.5 * exp(-length(at + slope * z - float2(0, foot * 0.55)) * 1.6));
        return 1 - exp(-color * 1.25);
      }

      // The chamber behind the cells.
      float3 Chamber(Hit hit, float3 eye, float3 way) {
        float3 p = hit.at;
        float px = hit.pixel;
        float3 end = _Tint.rgb;
        float3 color;
        if (hit.kind == FLOOR) {
          float r = length(p.xz);
          float2 tile = abs(frac(p.xz / 0.6 + 0.5) - 0.5) * 0.6;
          color = DARK * 2.4;
          color += CYAN * Beam(min(tile.x, tile.y), 0.003, px) * 0.16 * exp(-r * 0.2);
          // Rings and marks that tell where the middle and the front are.
          float rings = Beam(abs(r - 1.5), 0.008, px) + Beam(abs(r - 3), 0.006, px) * 0.6 + Beam(abs(r - 4.5), 0.006, px) * 0.6;
          float angle = atan2(p.x, p.z) / 6.2831853;
          rings += Beam(abs(frac(angle * 36 + 0.5) - 0.5) / 36 * 6.2831853 * r, 0.008, px) * Beam(abs(r - 1.42), 0.05, px) * 0.8;
          color += CYAN * rings * 0.42;
          // The light of the portal on the polished floor, and pulses on two rails beside the middle.
          float ahead = saturate(p.z / _Gate.z) * step(p.z, _Gate.z);
          color += end * exp(-abs(p.x) * 2.2) * ahead * ahead * 0.32;
          float rail = Beam(abs(abs(p.x) - _Gate.x * 0.5), 0.008, px) * step(0, p.z);
          float pulse = pow(frac(p.z * 0.22 + _Clock * 0.35), 8);
          color += lerp(end, 1, 0.2) * rail * (0.12 + pulse * _Stream) * ahead;
        } else if (hit.kind == WALL) {
          float u = hit.flat.x, y = p.y;
          // Twelve pointed arches all around, as firm as pillars.
          float width = WALL_AROUND / 12;
          float2 q = float2((frac(u / width) - 0.5) * width, y);
          float o = Pointed(q, width * 0.40, 2.6);
          float id = floor(u / width);
          float3 tone = fmod(id + 24, 2) < 1 ? VIOLET : CYAN * float3(0.8, 0.9, 1);
          color = lerp(DARK * 3, DARK, saturate(y / 5));
          color += tone * (Beam(abs(o), 0.016, px) * 0.75 + Beam(abs(o - 0.16), 0.007, px) * 0.4 + exp(-abs(o) * 7) * 0.06);
          // Data that falls behind the arches. Slow, thin and only downwards, so that nobody feels moved.
          float lane = u / 0.17;
          float seed = Hash(floor(lane) + 31);
          float drop = frac(y * (0.13 + seed * 0.12) + _Clock * (0.05 + 0.10 * seed) * (0.5 + _Stream) + seed * 17);
          float beads = step(0.35, frac(y * 9 + seed * 5)) * (0.45 + 0.55 * step(0.5, Hash(float2(floor(y * 9), floor(lane) + floor(_Clock * 2 + seed * 9)))));
          float rain = Beam(abs(frac(lane) - 0.5) * 0.17, 0.018, px) * pow(drop, 4) * beads * step(o, 0) * step(0.3, seed);
          color += (seed < 0.72 ? CYAN * float3(0.6, 1, 0.8) : seed < 0.88 ? VIOLET : GOLD) * rain * (0.28 + 0.5 * _Stream);
          // The horizon, and light that rises from it.
          color += CYAN * (Beam(abs(y - 0.03), 0.02, px) * 0.8 + Beam(abs(y - 1.1), 0.004, px) * 0.22);
          color += lerp(VIOLET, CYAN, 0.5 + 0.5 * sin(u * 0.6)) * exp(-y * 1.1) * 0.05;
          color += end * exp(-length(float2(p.x, y - 1)) * 0.6) * step(0, p.z) * 0.12;
          color *= 1 - smoothstep(4, CEILING, y) * 0.75;
        } else {
          float r = length(p.xz);
          float rib = abs(frac(atan2(p.x, p.z) / 6.2831853 * 12) - 0.5) / 12 * 6.2831853 * r;
          color = DARK + VIOLET * (Beam(rib, 0.02, px) * 0.12 + Beam(abs(r - 2.4), 0.02, px) * 0.2) * smoothstep(0.2, 1.5, r);
        }
        return color;
      }

      float4 frag(v2f i) : SV_Target {
        float2 uv = i.screen.xy / i.screen.w;
        float3 eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
        float3 way = normalize(mul((float3x3)unity_WorldToObject, i.world - _WorldSpaceCameraPos));
        float spread = length(fwidth(way)) * 0.6;
        Hit hit = Cast(eye, way, spread);
        float2 size = _Gate.xy;

        // The portal stands before everything else of the chamber.
        float door = 0, inside = 0;
        float3 doorColor = 0;
        float far = (_Gate.z - eye.z) / max(way.z, 1e-4);
        if (way.z > 0.02 && far < hit.away + 0.01) {
          const float FRAME = 0.22;
          float2 p = eye.xy + way.xy * far;
          float px = spread * far / max(way.z, 0.15);
          float foot = size.y - min(size.x * 0.9, size.y * 0.6);
          float o = Pointed(p, size.x * 0.5, foot);
          float up = saturate((_Door * (size.y + FRAME + 0.3) - p.y) / 0.02);
          door = saturate((FRAME - o) / px + 0.5) * step(0, p.y) * up;
          inside = saturate(-o / px + 0.5) * door;
          if (door > 0) {
            float3 frame = float3(0.006, 0.008, 0.014) * (1.5 + 3 * saturate(1 - abs(o - FRAME * 0.6) / 0.05));
            frame += _Tint.rgb * (Beam(abs(o - FRAME * 0.12), 0.008, px) + Beam(abs(o - FRAME * 0.7), 0.009, px) + exp(-abs(o) * 24) * 0.12) * 0.9;
            doorColor = inside > 0 ? lerp(frame, Corridor(p, way.xy / max(way.z, 0.05), size, px), inside) : frame;
            doorColor += _Tint.rgb * exp(-abs(_Door * (size.y + FRAME + 0.3) - p.y) * 14) * (1 - _Door);
          }
        }

        float age = Age(hit);
        if (_Calm > 0.5) {
          age = min(_Close, 1 - _Reveal);
          age = age * age * (3 - 2 * age);
          clip(age - 0.002);
          float3 calm = lerp(Chamber(hit, eye, way), doorColor, door);
          return float4(lerp(tex2Dlod(_WarpWorld, float4(uv, 0, 0)).rgb, calm, age), 1);
        }
        // The frame stays until the end, the opening is the first place where the next world shows.
        door = lerp(door * saturate(1 - _Reveal * 1.6), saturate(1 - _Reveal * 4), inside) * saturate(_Door * 4);
        // Whatever is not touched stays as it is, with all that is see-through in it.
        if (age <= 0 && door <= 0) discard;

        float3 here = tex2Dlod(_WarpWorld, float4(uv, 0, 0)).rgb;
        float3 color = here;
        if (age > 0) {
          // First its picture turns into one single colour with a line of light around it, then the piece shrinks and lets the chamber through.
          float3 piece = lerp(here, WorldAt(hit.middle, uv), smoothstep(0, 0.22, age));
          float edge = hit.edge * hit.cell;
          float glow = saturate(age * 5) * (1 - smoothstep(0.5, 0.95, age));
          float3 tone = hit.seed < 0.6 ? CYAN : hit.seed < 0.85 ? VIOLET : _Tint.rgb;
          piece = lerp(piece, dot(piece, float3(0.3, 0.5, 0.2)) * tone * 1.6 + tone * 0.02, smoothstep(0.15, 0.5, age));
          piece += tone * (Beam(edge, 0.006, hit.pixel) * 0.55 + exp(-edge * 40) * 0.10) * glow;
          float shrink = smoothstep(0.42, 1, age) * hit.cell * 0.5;
          float left = saturate((edge - shrink) / hit.pixel + 0.5) * step(age, 0.999);
          float3 behind = Chamber(hit, eye, way);
          // The rim of what is left burns.
          piece += tone * exp(-max(edge - shrink, 0) * 60) * smoothstep(0.42, 0.55, age) * 0.35;
          color = lerp(behind, piece, left);
        }
        return float4(lerp(color, doorColor, door), 1);
      }
      ENDHLSL
    }
  }
}
