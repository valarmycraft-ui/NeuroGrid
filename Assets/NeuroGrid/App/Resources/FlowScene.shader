// The little world in DataFlow, see FlowScene.cs: a window in a board with real depth behind it. The first pass cuts the hole, the last one closes it
// again for the hands. Colours of the path: solid green has arrived, dashed red has not, and violet if nobody knows how much there is.
Shader "NeuroGrid/FlowScene" {
  Properties {
    _Fade ("Opacity", Float) = 1
    _Share ("What has arrived, below 0 if unknown", Float) = -1
    _Travel ("How far the packets are", Float) = 0
    _Flow ("Whether anything flows", Float) = 0
    _End ("0 under way, 1 done, 2 failed, 3 stopped, 4 partly", Float) = 0
    _Window ("Half size of the window", Vector) = (0.3, 0.12, 0, 0)
  }
  SubShader {
    Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" }
    Stencil { Ref 1 ReadMask 1 Comp Equal }
    HLSLINCLUDE
    #pragma target 4.5
    #pragma vertex vert
    #pragma fragment frag
    #include "NeuroGrid.hlsl"
    float _Fade, _Share, _Travel, _Flow, _End;
    float4 _Window;
    // xyz, share of the way
    float4 _Way[16];
    int _WayCount;
    static const float3 GREEN = float3(0.056, 0.91, 0.35), RED = float3(1, 0.06, 0.09);

    struct Corner {
      float3 at : POSITION;
      float3 normal : NORMAL;
      float4 face : TEXCOORD0; // metres from the middle of the face, half its size
      float4 more : TEXCOORD1; // kind, along the way, a random number, height of the whole thing
    };
    struct v2f {
      float4 pos : SV_POSITION;
      float3 local : TEXCOORD0;
      nointerpolation float3 eye : TEXCOORD1;
      nointerpolation float3 normal : TEXCOORD2;
      float2 face : TEXCOORD3;
      nointerpolation float2 dims : TEXCOORD4;
      nointerpolation float4 more : TEXCOORD5;
    };
    #define HOLE 0
    #define BLOCK 1
    #define PATH 2
    #define PACKET 3
    #define PORTAL 4
    #define GROUND 5
    #define LEADER 6

    v2f Place(Corner v) {
      v2f o;
      o.local = v.at;
      o.pos = UnityObjectToClipPos(v.at);
      o.eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
      o.normal = v.normal;
      o.face = v.face.xy;
      o.dims = v.face.zw;
      o.more = v.more;
      return o;
    }
    // How much of the window lies before a point, so that nothing hangs over its edge.
    float Seen(v2f i) {
      float3 way = i.local - i.eye;
      float2 at = i.eye.xy - way.xy * (i.eye.z / (abs(way.z) < 1e-5 ? 1e-5 : way.z));
      float2 e = _Window.xy - abs(at);
      return saturate(min(e.x, e.y) / 0.022);
    }
    ENDHLSL

    Pass {
      ZTest Always
      ZWrite On
      Cull Off
      Blend SrcAlpha OneMinusSrcAlpha
      HLSLPROGRAM
      v2f vert(Corner v) {
        v2f o = Place(v);
        #if UNITY_REVERSED_Z
        o.pos.z = 1e-6 * o.pos.w;
        #else
        o.pos.z = (1 - 1e-6) * o.pos.w;
        #endif
        if (abs(v.more.x - HOLE) > 0.1) o.pos = 0;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float2 p = i.local.xy / _Window.xy;
        float3 color = float3(0.0012, 0.0026, 0.0065) + VIOLET * 0.007 * exp(-dot(p * float2(1.1, 1.7), p * float2(1.1, 1.7))) + CYAN * 0.002 * saturate(-p.y);
        return float4(color, 0.75 * _Fade);
      }
      ENDHLSL
    }

    Pass {
      ZTest LEqual
      ZWrite On
      Cull Back
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      float3 OnWay(float t) {
        int k = 1;
        [loop] while (k < _WayCount - 1 && _Way[k].w < t) k++;
        float4 a = _Way[k - 1], b = _Way[k];
        return lerp(a.xyz, b.xyz, saturate((t - a.w) / max(b.w - a.w, 1e-4)));
      }
      v2f vert(Corner v) {
        bool gone = v.more.x < BLOCK - 0.1 || v.more.x > PACKET + 0.1;
        if (v.more.x > PACKET - 0.1 && !gone) {
          // They run as far as things have arrived and become part of the way there.
          float t = frac(v.more.y + _Travel);
          float goal = _Share < 0 ? 1 : _Share;
          float size = saturate(t * 14) * saturate((goal - t) * 20) * _Flow;
          v.at = OnWay(t) + v.at * size;
          gone = size < 0.02;
        }
        v2f o = Place(v);
        if (gone) o.pos = 0;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float seen = Seen(i);
        clip(seen - 0.01);
        float2 e2 = i.dims - abs(i.face);
        float e = min(e2.x, e2.y);
        float px = max(max(fwidth(i.face.x), fwidth(i.face.y)), 1e-6);
        float3 view = normalize(i.local - i.eye);
        float facing = saturate(-dot(view, i.normal));
        float kind = i.more.x, r = i.more.z;
        float up = i.normal.y;
        float3 color;
        if (kind < BLOCK + 0.5) {
          // more.y: -1 where things come from, 1 where they go, 0 in between.
          float3 tone = i.more.y < -0.5 ? CYAN : i.more.y > 0.5 ? lerp(VIOLET, float3(0.9, 0.12, 0.85), 0.45) : lerp(CYAN, VIOLET, 0.3);
          if (i.more.y > 0.5) tone = _End > 3.5 ? float3(1, 0.3, 0.02) : _End > 2.5 ? CYAN * 0.35 : _End > 1.5 ? RED : _End > 0.5 ? GREEN : tone;
          float line1 = Beam(e, 0.0009, px);
          float inner = Beam(abs(e - 0.0042), 0.0003, px) * 0.35;
          // Drawers with little lamps on the sides, a plain lid on top.
          float shelf = 0;
          float3 lamps = 0;
          if (up < 0.5 && abs(i.more.y) > 0.5) {
            float rows = max(1, round(i.dims.y * 2 / 0.0085));
            float k = (i.face.y / (i.dims.y * 2) + 0.5) * rows;
            float cell = i.dims.y * 2 / rows;
            shelf = Beam(abs(frac(k) - 0.5) * -cell + cell * 0.5, 0.0004, px) * 0.3 * step(0.003, e2.x);
            float2 q = float2(abs(i.face.x) - i.dims.x * 0.55, (frac(k) - 0.5) * cell);
            float beat = lerp(0.7, 0.45 + 0.55 * step(0.35, frac(_NgTime * (0.4 + r) + Hash(floor(k) + r * 31))), _NgLife * _Flow);
            lamps = lerp(tone, 1, 0.5) * saturate((0.0016 - max(abs(q.x) - 0.0035, abs(q.y))) / px + 0.5) * beat * 0.8;
          }
          float glass = 0.045 + 0.09 * saturate(up) + 0.05 * exp(-e * 260) + 0.1 * pow(1 - facing, 3);
          color = tone * (glass * (0.7 + 0.6 * r) + line1 * 0.95 + inner + shelf * 0.5 + exp(-e * 700) * 0.18) + lamps;
        } else if (kind < PATH + 0.5) {
          float along = i.more.y;
          float known = step(0, _Share);
          float there = known * step(along, _Share + 0.0001);
          float wave = lerp(0.5, 0.5 + 0.5 * sin(along * 60 - _NgTime * 5), _NgLife * _Flow);
          float3 tone = lerp(lerp(CYAN, VIOLET, 0.6) * (0.35 + 0.65 * wave), lerp(RED, GREEN, there), known);
          // What is missing is a row of thin dashes, so that it does not only differ by its colour.
          float solid = known > 0.5 ? there : 0.5;
          float body = lerp(0.20, 0.62, solid) + 0.25 * saturate(up) * solid;
          float rim = Beam(e, 0.0007, px);
          float head = known * exp(-abs(along - _Share) * 45) * _Flow;
          color = tone * (body + rim * lerp(0.75, 0.5, solid)) + lerp(tone, 1, 0.6) * head * 0.6;
        } else {
          float3 tone = _Share < 0 ? CYAN : GREEN;
          color = lerp(tone, 1, 0.55) * (0.65 + 0.35 * saturate(up)) + Beam(e, 0.0006, px) * 0.5;
        }
        return float4(color * seen, seen) * _Fade;
      }
      ENDHLSL
    }

    Pass {
      ZTest LEqual
      ZWrite Off
      Cull Off
      Blend One One
      HLSLPROGRAM
      v2f vert(Corner v) {
        v2f o = Place(v);
        if (v.more.x < PORTAL - 0.1) o.pos = 0;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float seen = Seen(i);
        clip(seen - 0.01);
        float kind = i.more.x;
        float3 color = 0;
        if (kind > LEADER - 0.5) {
          color = (i.more.y < 0 ? CYAN : lerp(VIOLET, 1, 0.3)) * 0.35;
        } else if (kind > GROUND - 0.5) {
          // Tiles, brightest below the way, that fade out before they end.
          float2 g = i.face / i.more.y;
          float px = max(max(fwidth(g.x), fwidth(g.y)), 1e-5);
          float2 d = 0.5 - abs(frac(g) - 0.5);
          float lines = Beam(min(d.x, d.y), 0.012, px);
          float dots = saturate((0.07 - max(d.x, d.y)) / px + 0.5);
          float away = length(i.local.xz / float2(_Window.x * 1.05, 0.17));
          float tile = Hash(floor(g));
          float fade = exp(-away * away * 1.5);
          color = lerp(CYAN, VIOLET, saturate(i.local.x / _Window.x * 0.5 + 0.5)) * (lines * 0.16 + dots * 0.25 + step(0.86, tile) * 0.035) * fade;
        } else {
          // The portal: rings of light that turn into its middle, bright at the rim.
          float2 p = i.face / i.dims.x;
          float r = length(p);
          float a = atan2(p.y, p.x);
          float t = _NgTime * _NgLife * (0.25 + 0.75 * _Flow);
          float px = max(fwidth(r), 1e-4);
          float sum = 0;
          [unroll] for (int k = 0; k < 5; k++) {
            float at = 0.80 - k * 0.115 + 0.035 * sin(a * (2 + k) + t * (1.1 + k * 0.35) + k * 2.1);
            float arc = 0.45 + 0.55 * sin(a * (1 + k % 3) - t * (1.7 - k * 0.2) + k * 1.7);
            sum += (Beam(abs(r - at), 0.010, px) + 0.35 * exp(-abs(r - at) * 26)) * (0.35 + 0.65 * arc * arc) * (1 - k * 0.13);
          }
          float swirl = pow(0.5 + 0.5 * sin(a * 3 + log(max(r, 0.02)) * 5 + t * 2.2), 3) * exp(-pow((r - 0.42) * 3.2, 2));
          float halo = exp(-max(r - 0.82, 0) * 11) * smoothstep(0.35, 0.85, r) * 0.22;
          float3 tone = lerp(float3(0.10, 0.32, 1), VIOLET, 0.35 + 0.35 * sin(a + t * 0.5));
          color = (tone * (sum * 0.75 + swirl * 0.28 + halo) + lerp(tone, 1, 0.5) * exp(-r * r * 26) * 0.35) * saturate((1 - r) * 7);
          color *= 0.55 + 0.45 * max(_Flow, step(0.5, _End) * step(_End, 1.5));
        }
        return float4(color * seen * _Fade, 0);
      }
      ENDHLSL
    }

    Pass {
      ZTest Always
      ZWrite On
      Cull Off
      ColorMask 0
      HLSLPROGRAM
      v2f vert(Corner v) {
        v2f o = Place(v);
        if (abs(v.more.x - HOLE) > 0.1) o.pos = 0;
        return o;
      }
      float4 frag(v2f i) : SV_Target { return 0; }
      ENDHLSL
    }
  }
}
