// Everything on a board except letters and pictures, see UiPaint.cs. Boards are drawn over whatever is in front of them, except those that
// stand in the room. So that hands and rays still know where they are, the glass writes its depth and marks its pixels in the stencil.
Shader "NeuroGrid/Board" {
  Properties {
    _Fade ("Opacity", Float) = 1
    _Bright ("Darker behind a question", Float) = 1
    _Test ("Depth test", Float) = 8
    _Back ("How far its depth lies behind it", Float) = 0
  }
  SubShader {
    Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" }
    HLSLINCLUDE
    #pragma target 4.5
    #include "NeuroGrid.hlsl"
    float _Fade, _Bright;
    struct Corner {
      float3 at : POSITION;
      float4 place : TEXCOORD0; // within the shape, half its size
      float4 style : TEXCOORD1; // radius, width of the edge, glow, kind
      float4 more : TEXCOORD2; // two numbers of the kind, lowest and highest visible y
      float4 fill : TEXCOORD3;
      float4 edge : TEXCOORD4;
    };
    struct v2f {
      float4 pos : SV_POSITION;
      float2 place : TEXCOORD0;
      float y : TEXCOORD1;
      float3 world : TEXCOORD2;
      nointerpolation float2 size : TEXCOORD3;
      nointerpolation float4 style : TEXCOORD4;
      nointerpolation float4 more : TEXCOORD5;
      nointerpolation float4 fill : TEXCOORD6;
      nointerpolation float4 edge : TEXCOORD7;
    };
    v2f Common(Corner v) {
      v2f o;
      o.world = mul(unity_ObjectToWorld, float4(v.at, 1)).xyz;
      o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
      o.place = v.place.xy;
      o.y = v.at.y;
      o.size = v.place.zw;
      o.style = v.style;
      o.more = v.more;
      o.fill = float4(GammaToLinearSpace(v.fill.rgb), v.fill.a);
      o.edge = float4(GammaToLinearSpace(v.edge.rgb), v.edge.a);
      return o;
    }
    // Round corners, and two that are cut off.
    float Shape(float2 p, float2 size, float radius, float cut) {
      radius = min(radius, min(size.x, size.y));
      float2 q = abs(p) - size + radius;
      float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
      float slant = (abs(p.x + p.y) - (size.x + size.y - cut)) * 0.7071;
      return cut > 0 ? max(d, slant) : d;
    }
    ENDHLSL

    Pass {
      ColorMask 0
      ZWrite On
      ZTest [_Test]
      Offset [_Back], [_Back]
      Cull Off
      Stencil { Ref 1 WriteMask 1 Pass Replace }
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      v2f vert(Corner v) {
        v2f o = Common(v);
        if (abs(v.style.w - 1) > 0.1) o.pos = 0;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        clip(-Shape(i.place, i.size, i.style.x, i.more.x));
        return 0;
      }
      ENDHLSL
    }

    Pass {
      ZWrite Off
      ZTest [_Test]
      Cull Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      v2f vert(Corner v) { return Common(v); }

      float4 frag(v2f i) : SV_Target {
        clip(float2(i.y - i.more.z, i.more.w - i.y));
        float kind = i.style.w;
        float2 p = i.place;
        float px = max(length(float2(ddx(p.x), ddy(p.x))) + length(float2(ddx(p.y), ddy(p.y))), 1e-6) * 0.6;
        float3 color;
        float alpha;
        if (kind > 2.5 && kind < 3.5) {
          // Symbols.
          float2 ink = IconInk(i.style.x, p / (2 * i.size) + 0.5, i.style.y);
          alpha = ink.x * i.fill.a;
          color = i.fill.rgb * (alpha + ink.y * i.style.z * 0.22 * i.fill.a);
        } else if (kind > 1.5 && kind < 2.5) {
          // Light that a board throws around itself.
          float d = max(Shape(p, i.size, i.style.x, i.more.x), 0);
          color = i.edge.rgb * exp(-d * 105) * 0.055 * saturate((0.05 - d) * 40);
          alpha = 0;
        } else {
          float d;
          if (kind > 3.5 && kind < 4.5) {
            float r = length(p);
            float turn = atan2(p.x, p.y) - i.more.x;
            turn = abs(turn - 6.2831853 * round(turn / 6.2831853));
            d = max(max(i.style.x - r, r - i.size.x), (turn - i.more.y) * r);
          } else d = Shape(p, i.size, i.style.x, kind < 1.5 ? i.more.x : 0);
          float inside = saturate(0.5 - d / px);
          float width = i.style.y;
          float line1 = width > 0 ? Beam(abs(d + width * 0.6), width * 0.6, px) * i.edge.a : 0;
          if (kind > 0.5 && kind < 1.5) {
            // Glass: dark, a little lighter above, mirrors the hall, and light runs in from its edge.
            float3 n = normalize(float3(unity_ObjectToWorld._m02, unity_ObjectToWorld._m12, unity_ObjectToWorld._m22));
            float3 view = normalize(i.world - _WorldSpaceCameraPos);
            if (dot(view, n) > 0) n = -n;
            float up = p.y / i.size.y * 0.5 + 0.5;
            color = lerp(float3(0.0012, 0.003, 0.006), float3(0.004, 0.0085, 0.015), up * up);
            color += Mirror(reflect(view, n)) * 0.022;
            color += i.edge.rgb * (exp(d * 130) * 0.09 + exp(d * 28) * 0.014);
            // A second, finer line inside, broken at the corners that are cut.
            float second = Beam(abs(d + 0.0075), 0.0004, px) * smoothstep(0.02, 0.05, abs(abs(p.x) - i.size.x) + abs(abs(p.y) - i.size.y));
            color += i.edge.rgb * (line1 * 0.85 + second * 0.16);
            // White letters behind it could still be read if even a hundredth of them came through.
            alpha = inside;
            color *= inside;
          } else {
            alpha = i.fill.a * inside;
            float3 fill = i.fill.rgb;
            if (kind > 3.5 && kind < 4.5) {
              // Wheels have no glass below them.
              fill = lerp(float3(0.0012, 0.003, 0.006), fill, i.fill.a);
              alpha = inside;
            }
            if (kind > 4.5) alpha *= 0.25 + 0.75 * smoothstep(0.35, 0.5, abs(frac((p.x + p.y) * 42 - _NgTime * 1.1) - 0.5) + 0.12);
            color = fill * alpha;
            // The edge itself, and light on both sides of it.
            float3 shine = width > 0 ? i.edge.rgb : i.fill.rgb;
            float strong = width > 0 ? i.edge.a : i.fill.a;
            float glow = i.style.z * strong * (exp(-max(d, 0) * 420) * step(0, d) * 0.45 + step(d, 0) * exp(d * 170) * 0.22 * step(1e-6, width));
            color = color * (1 - line1) + i.edge.rgb * line1 + shine * glow * saturate((0.012 - d) * 400);
            alpha = max(alpha, line1);
          }
        }
        return float4(color * _Bright, alpha) * _Fade;
      }
      ENDHLSL
    }
  }
}
