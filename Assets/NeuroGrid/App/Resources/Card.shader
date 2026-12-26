// A file: a small golden plate of glass with its symbol. One layer, solid, so that hundreds of them cost little.
Shader "NeuroGrid/Card" {
  SubShader {
    Tags { "Queue" = "Geometry-10" "RenderType" = "Opaque" }
    Pass {
      Cull Back
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "Boxes.hlsl"
      struct v2f {
        float4 pos : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 local : TEXCOORD1;
        nointerpolation float3 normal : TEXCOORD2;
        nointerpolation float3 eye : TEXCOORD3;
        nointerpolation float part : TEXCOORD4;
        nointerpolation uint index : TEXCOORD5;
      };
      v2f vert(Corner v) {
        uint index = v.instance;
        Box box = _Boxes[index];
        float cut = 0.24 * min(box.size.x, box.size.y);
        float3 p = v.unit * box.size + v.offset.xyz * cut;
        v2f o;
        o.local = p;
        o.eye = EyeIn(box);
        // What a hand points at comes a little closer.
        float near = max(box.hot, box.meant * 0.6);
        p.xy = (p.xy - float2(0, box.size.y * 0.5)) * (1 + 0.06 * near) + float2(0, box.size.y * 0.5);
        p.z -= near * 0.022;
        o.world = ToWorld(box, p);
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        if (box.size.y <= 0) o.pos = 0;
        o.normal = WayToWorld(box, v.normal);
        o.part = v.offset.w;
        o.index = index;
        return o;
      }

      // Distance to the outline, below 0 inside.
      float Outline(float2 p, float2 size, float cut) {
        float2 q = abs(p - float2(0, size.y * 0.5)) - size * 0.5;
        return max(max(q.x, q.y), (p.x - size.x * 0.5 + p.y - size.y + cut) * 0.7071);
      }

      float4 frag(v2f i) : SV_Target {
        Box box = _Boxes[i.index];
        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, i.normal));
        float rim = pow(1 - facing, 4);
        float3 mirror = Mirror(reflect(view, i.normal)) * (0.07 + 0.6 * rim);
        float light = max(0.12, 1 + box.glow + box.hot * 0.9 + box.meant * 0.6 * Breath());
        float3 tint = lerp(box.tint, float3(0.55, 0.93, 1), box.chosen * 0.75);
        if (i.part > 0.5 && i.part < 1.5) return float4(Fog(tint * (0.16 + 0.30 * facing) * light + mirror, i.world), 1);

        float2 p = i.local.xy;
        float2 size = box.size.xy;
        float s = min(size.x, size.y);
        float cut = 0.24 * s;
        float d = -Outline(p, size, cut);
        float px = max(fwidth(d), 1e-5);
        float up = p.y / size.y;
        // Dark glass that is lit from its lower edge, with light running in from the outline.
        float3 color = tint * (0.008 + 0.045 * exp(-up * 3.4)) * light + mirror;
        color += tint * (exp(-d / s * 30) * 0.24 + exp(-d / s * 8) * 0.035) * light;
        color += lerp(tint, 1, 0.22) * Beam(d, 0.012 * s, px) * light;
        color += tint * ( Beam(abs(d - 0.055 * s), 0.004 * s, px) * 0.22) * light;
        // The corner is folded.
        float fold = (size.x * 0.5 - p.x) + (size.y - p.y) - cut;
        float2 inner = float2(size.x * 0.5 - cut * 1.12, size.y - cut * 1.12);
        float folded = step(inner.x, p.x) * step(inner.y, p.y);
        color += tint * folded * (0.10 + Beam(min(p.x - inner.x, p.y - inner.y), 0.006 * s, px) * 0.6) * light;
        if (i.part > 1.5) {
          // From behind only its outline and some lines.
          float rows = Beam(abs(frac(up * 9) - 0.5) * size.y / 9, 0.006 * s, px) * step(0.12, up) * step(up, 0.7) * step(abs(p.x), size.x * 0.32);
          return float4(Fog(color + tint * rows * 0.12 * light, i.world), 1);
        }
        float2 uv = (p - float2(0, size.y * 0.47)) / (s * 0.66) + 0.5;
        float2 ink = IconInk(box.icon, uv, 0.25);
        // The light of the symbol lies a little deeper than its lines.
        float2 deep = (i.local.xy - i.eye.xy) / max(0.05, i.local.z - i.eye.z) * 0.05;
        float2 under = IconInk(box.icon, uv + deep, 0.4);
        color += box.ink * under.y * 0.13 * light;
        color = lerp(color, lerp(box.ink, 1, 0.12) * (0.85 + 0.25 * light), ink.x);
        // Signs: selected above left, what is going to happen to it below right.
        if (box.chosen > 0.01 || box.sign > 0.5) {
          float r = 0.17 * s;
          float2 c = float2(-size.x * 0.5 + r * 1.15, size.y - r * 1.15);
          float3 tone = float3(0.35, 0.95, 1);
          float icon = 42, shown = box.chosen;
          if (p.y < size.y * 0.5) {
            c = float2(size.x * 0.5 - r * 1.15, r * 1.15);
            shown = step(0.5, box.sign);
            icon = box.sign > 2.5 ? 20 : box.sign > 1.5 ? 39 : 38;
            tone = box.sign > 2.5 ? float3(1, 0.09, 0.13) : box.sign > 1.5 ? float3(1, 0.25, 0.045) : CYAN;
          }
          float2 q = (p - c) / r;
          float2 a = abs(q);
          float o = max(max(a.x, a.y), (a.x + a.y) * 0.7071);
          // Not from q, which jumps in the middle of the card.
          float po = px * 1.2 / r;
          float2 mark = IconInk(icon, q * 0.62 + 0.5, 0.9, po * 0.62);
          float3 plate = tone * 0.06 + tone * Beam(abs(o - 0.9), 0.07, po) + lerp(tone, 1, 0.55) * mark.x;
          color = lerp(color, plate, saturate((1 - o) / po + 0.5) * shown);
        }
        return float4(Fog(color, i.world), 1);
      }
      ENDHLSL
    }
  }
}
