// The panes of a crate and what can be seen behind them. Its inside is not made of triangles: every pixel of a pane follows the ray
// to the walls, the floor and the stacks of data, so one layer is enough.
Shader "NeuroGrid/CrateGlass" {
  SubShader {
    Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
    Pass {
      Cull Back
      ZWrite Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "Boxes.hlsl"
      struct v2f {
        float4 pos : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 local : TEXCOORD1;
        float3 at : TEXCOORD2;
        nointerpolation float3 dims : TEXCOORD3;
        nointerpolation float3 normal : TEXCOORD4;
        nointerpolation float3 face : TEXCOORD5;
        nointerpolation float3 eye : TEXCOORD6;
        nointerpolation float part : TEXCOORD7;
        nointerpolation uint index : TEXCOORD8;
      };
      v2f vert(Corner v) {
        uint index = _Sorted > 0.5 ? (uint)_Order[v.instance] : v.instance;
        Box box = _Boxes[index];
        float detail = CrateDetail(box.size);
        float3 p = v.unit * box.size + v.offset.xyz * detail;
        float part = v.offset.w;
        float3 n = v.normal;
        if (part >= 100) {
          part -= 100;
          p = TurnLid(p, box.size, detail, box.open);
          float angle = min(box.open, 1) * 1.83;
          n = float3(n.x, n.y * cos(angle) - n.z * sin(angle), n.y * sin(angle) + n.z * cos(angle));
        }
        v2f o;
        o.world = ToWorld(box, p);
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        bool gone = box.size.y <= 0 || part == 5 && box.open < 0.02 || part == 6 && max(box.hot, max(box.chosen, box.meant)) < 0.01 || part == 7 && box.chosen < 0.02 || part == 8 && box.sign < 0.5;
        if (gone) o.pos = 0;
        o.local = p;
        o.dims = v.share.xyz * box.size + v.length.xyz * detail;
        o.at = v.corner * o.dims;
        o.face = v.normal;
        o.normal = WayToWorld(box, n);
        o.eye = EyeIn(box);
        o.part = part;
        o.index = index;
        return o;
      }

      // The inside of the crate, seen from `from` along `way`, in metres of the crate.
      float3 Inside(Box box, float3 from, float3 way, float detail, float3 eye) {
        float3 low = float3(-box.size.x * 0.5 + 0.02 * detail, 0.02 * detail, -box.size.z * 0.5 + 0.02 * detail);
        float3 high = float3(box.size.x * 0.5 - 0.02 * detail, box.size.y - LID * detail, box.size.z * 0.5 - 0.02 * detail);
        way = abs(way) < 1e-4 ? 1e-4 : way;
        float3 far3 = (lerp(low, high, step(0, way)) - from) / way;
        float reach = min(far3.x, min(far3.y, far3.z));
        float3 hit = from + way * reach;
        float3 size = high - low;
        float up = (hit.y - low.y) / size.y;
        // Width of a pixel there. Told from the direction, because the place jumps where two walls meet.
        float pixel = length(hit - eye) * length(fwidth(normalize(from - eye))) * 0.8 + 1e-5;
        float3 color;
        if (far3.y <= reach + 1e-5) {
          // Floor or lid from inside.
          float2 g = (hit.xz - low.xz) / size.xz;
          float2 m = min(g, 1 - g);
          float middle = saturate(min(m.x, m.y) * 3);
          color = way.y < 0 ? box.ink * (0.045 + 0.20 * middle) : box.tint * 0.03;
        } else {
          // Walls of planks, lit from below.
          bool side = far3.x <= reach + 1e-5;
          float along = side ? hit.z - low.z : hit.x - low.x;
          float planks = (side ? size.z : size.x) / max(1, round((side ? size.z : size.x) / (0.085 * detail)));
          float k = along / planks;
          // Seen along the wall the lines come close together.
          float slant = max(abs(side ? way.x : way.z) / length(way), 0.08);
          float groove = Beam(abs(frac(k + 0.5) - 0.5) * planks, 0.0018 * detail, pixel / slant) * saturate(slant * 5);
          float tone = 0.7 + 0.3 * Hash(floor(k) + (side ? 7.0 : 0.0));
          color = box.ink * exp(-up * 4.6) * 0.17 * tone + box.tint * (0.022 + 0.03 * up) * tone;
          color += box.tint * groove * 0.16 * (0.5 + up) + box.ink * groove * exp(-up * 3) * 0.35;
        }

        // Stacks of data on the floor. A walk through a field of 6 x 6 of them.
        if (box.fill >= 0) {
          const float n = 6;
          float2 cell = size.xz / n;
          float2 at = (from.xz - low.xz) / cell;
          float2 dir = way.xz / cell;
          float2 id = clamp(floor(at), 0, n - 1);
          float2 stepTo = sign(dir);
          float2 next = (id + max(stepTo, 0) - at) / dir;
          float2 delta = abs(1 / dir);
          float t = 0;
          float3 face = 0;
          [loop] for (int i = 0; i < 12; i++) {
            float r = Hash(id + 3.7);
            float tall = r < 0.25 + box.fill * 0.75 ? size.y * (0.08 + (0.12 + 0.5 * box.fill) * Hash(id + 11.3)) : 0;
            float leave = min(min(next.x, next.y), reach);
            float2 inCell = abs(at + dir * t - id - 0.5);
            // The stacks are a little smaller than their cells.
            float2 gap = 0.42;
            float2 enter2 = (id + 0.5 - stepTo * gap - at) / dir;
            float2 exit2 = (id + 0.5 + stepTo * gap - at) / dir;
            float a = max(max(enter2.x, enter2.y), 0), b = min(exit2.x, exit2.y);
            float roof = (low.y + tall - from.y) / way.y;
            if (tall > 0) {
              float y = from.y + way.y * a;
              bool sideHit = b > a && y < low.y + tall;
              bool roofHit = !sideHit && way.y < 0 && roof > a && roof < b;
              if (sideHit || roofHit) {
                float3 q = from + way * (sideHit ? a : roof);
                float2 c = (q.xz - low.xz) / cell - id - 0.5;
                float hy = (q.y - low.y) / tall;
                float2 rim2 = gap - abs(c);
                float edgeX = roofHit ? min(rim2.x, rim2.y) : max(rim2.x, rim2.y);
                float e = roofHit ? edgeX * cell.x : min(edgeX * cell.x, tall - (q.y - low.y));
                // fwidth would jump from one stack to the next.
                float px = pixel * 1.3;
                float light = Beam(e, 0.0022 * detail, px);
                float leaves = roofHit ? 1 : 0.75 + 0.25 * step(0.4, frac((q.y - low.y) / (0.022 * detail)));
                float3 own = lerp(box.ink, float3(1, 0.85, 0.6), r * 0.4);
                color = own * ((roofHit ? 0.11 : 0.015 + 0.085 * exp(-hy * 2.2)) * leaves + light * 0.95 + exp(-e * 90 / detail) * 0.08);
                break;
              }
            }
            if (leave >= reach) break;
            if (next.x < next.y) { id.x += stepTo.x; next.x += delta.x; } else { id.y += stepTo.y; next.y += delta.y; }
            if (id.x < 0 || id.y < 0 || id.x >= n || id.y >= n) break;
          }
        }
        return color;
      }

      float4 Sign(float icon, float3 tone, float2 uv, float shown) {
        float2 p = (uv - 0.5) * 2;
        // An octagon.
        float2 q = abs(p);
        float d = max(max(q.x, q.y), (q.x + q.y) * 0.7071);
        float px = fwidth(d);
        float plate = saturate((0.94 - d) / px + 0.5);
        float edge = Beam(abs(d - 0.86), 0.05, px);
        float2 ink = IconInk(icon, (uv - 0.5) / 0.66 + 0.5, 0.5);
        float3 color = tone * 0.10 + tone * edge + lerp(tone, 1, 0.6) * ink.x + tone * ink.y * 0.12;
        return float4(color, 0.92) * plate * shown;
      }

      float4 frag(v2f i) : SV_Target {
        Box box = _Boxes[i.index];
        float detail = CrateDetail(box.size);
        float fog = exp(-pow(length(i.world - _WorldSpaceCameraPos) * 0.017, 2));
        float light = max(0.12, 1 + box.glow + box.hot * 0.7 + box.meant * 0.4 * Breath());
        float2 across;
        float2 e = FaceEdge(i.at, i.dims, i.face, across);
        if (i.part > 5.5 && i.part < 6.5) {
          // The ring on the floor: two lines and a rim of marks that wanders around it.
          float2 p = i.local.xz / (box.size.xz * 0.5 + 0.2 * detail);
          float r = length(p);
          float px = max(fwidth(r), 1e-4);
          float angle = atan2(p.y, p.x) / 6.2831853 * 48 + _NgTime * _NgLife * 0.8;
          float marks = smoothstep(0.18, 0.12, abs(frac(angle) - 0.5) * 0.5) * Beam(abs(r - 0.86), 0.022, px);
          float ring = Beam(abs(r - 0.96), 0.008, px) + 0.5 * Beam(abs(r - 0.79), 0.005, px) + marks * 0.6;
          float shown = max(box.hot * 0.5, max(box.chosen, box.meant * Breath()));
          float3 tone = lerp(box.ink, float3(0.6, 0.95, 1), box.chosen);
          float halo = exp(-abs(r - 0.9) * 12) * 0.12 * step(r, 1);
          return float4(tone * (ring + halo) * shown * fog, 0);
        }
        if (i.part > 6.5 && i.part < 7.5) return Sign(42, float3(0.35, 0.95, 1), across, box.chosen);
        if (i.part > 7.5 && i.part < 8.5) return box.sign > 2.5 ? Sign(20, float3(1, 0.09, 0.13), across, 1) : box.sign > 1.5 ? Sign(39, float3(1, 0.25, 0.045), across, 1) : Sign(38, CYAN, across, 1);

        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, i.normal));
        float rim = pow(1 - facing, 4);
        float3 way = normalize(i.local - i.eye);
        float3 mirror = Mirror(reflect(view, i.normal)) * (0.10 + 0.7 * rim);
        float d = min(e.x, e.y) / detail;
        float3 inside;
        float alpha;
        if (i.part > 8.5) {
          // The lid: a pane of its own, through which the inside shines while it is closed.
          bool below = i.face.y < 0;
          inside = box.open < 0.02 ? Inside(box, i.local, way, detail, i.eye) * 0.55 : (below ? box.ink * 0.035 : 0) + box.tint * 0.03;
          alpha = box.open < 0.02 ? 0.92 : 0.45;
        } else {
          // Open crates are there to look into, and what stands in them is made of real things.
          float open = saturate(box.open * 1.5);
          inside = Inside(box, i.local, way, detail, i.eye) * lerp(1, 0.25, open);
          alpha = lerp(0.95, 0.22, open);
          if (i.part > 4.5) (inside *= 0.8, alpha *= 0.4, mirror *= 0.3);
        }
        // Light that runs into the pane from its frame, and fine scratches of brushed glass.
        float spread = exp(-d * 26) * 0.17 + exp(-d * 7) * 0.035;
        float3 color = inside * (0.6 + 0.4 * light) + box.tint * spread * light + mirror + box.tint * rim * 0.06;
        // The front is a little darker in the middle, so that names can be read.
        if (i.face.z < -0.5 && i.part < 4.5) {
          float middle = smoothstep(0, 0.12, min(e.x, e.y));
          color *= 1 - 0.55 * middle;
          float3 q = i.local;
          float2 at = float2(q.x / box.size.x, q.y / (box.size.y - LID * detail));
          // The symbol above the name.
          float edge = min(box.size.x, box.size.y) * 0.30;
          float2 uv = float2(q.x / edge + 0.5, (q.y - (box.size.y - LID * detail) * 0.735) / edge + 0.5);
          if (box.icon > 0.5 && max(abs(uv.x - 0.5), abs(uv.y - 0.5)) < 0.5) {
            float2 ink = IconInk(box.icon, uv, 0.12);
            color = lerp(color, box.ink * 1.05 * (0.75 + 0.25 * light), ink.x) + box.ink * ink.y * 0.16;
          }
        }
        return float4(color * fog, alpha * fog);
      }
      ENDHLSL
    }
    // Closed crates hide what is drawn later behind them, or the names of a whole row would shine through each other.
    Pass {
      Cull Back
      ZWrite On
      ColorMask 0
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "Boxes.hlsl"
      float4 vert(Corner v) : SV_POSITION {
        Box box = BoxOf(v.instance);
        float part = v.offset.w;
        bool pane = part < 4.5 || part > 100;
        if (!pane || box.open > 0.02 || box.size.y <= 0) return 0;
        return mul(UNITY_MATRIX_VP, float4(ToWorld(box, v.unit * box.size + v.offset.xyz * CrateDetail(box.size)), 1));
      }
      void frag() { }
      ENDHLSL
    }
  }
}
