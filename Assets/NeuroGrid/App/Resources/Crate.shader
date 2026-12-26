// Frame, fittings and latches of a crate: thick, lit glass and dark metal. Its panes are in CrateGlass.
Shader "NeuroGrid/Crate" {
  SubShader {
    Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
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
        float3 at : TEXCOORD1;
        nointerpolation float3 dims : TEXCOORD2;
        nointerpolation float3 normal : TEXCOORD3;
        nointerpolation float3 local : TEXCOORD4;
        nointerpolation float4 tint : TEXCOORD5; // a: part
        nointerpolation float3 ink : TEXCOORD6;
        nointerpolation float2 glow : TEXCOORD7; // light, detail
      };
      v2f vert(Corner v) {
        Box box = BoxOf(v.instance);
        float detail = CrateDetail(box.size);
        float3 p = v.unit * box.size + v.offset.xyz * detail;
        float3 n = v.normal;
        float part = v.offset.w;
        if (part >= 100) {
          part -= 100;
          p = TurnLid(p, box.size, detail, box.open);
          float angle = min(box.open, 1) * 1.83;
          n = float3(n.x, n.y * cos(angle) - n.z * sin(angle), n.y * sin(angle) + n.z * cos(angle));
        }
        v2f o;
        o.world = ToWorld(box, p);
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        // The light between lid and body has no place once the lid is open.
        if (box.size.y <= 0 || part == 3 && box.open > 0.02) o.pos = 0;
        o.dims = v.share.xyz * box.size + v.length.xyz * detail;
        o.at = v.corner * o.dims;
        o.local = v.normal;
        o.normal = WayToWorld(box, n);
        o.tint = float4(lerp(box.tint, float3(0.75, 0.95, 1), box.chosen * 0.45), part);
        o.ink = box.ink;
        o.glow = float2(max(0.12, 1 + box.glow + box.hot * 0.8 + box.chosen * 0.35 + box.meant * 0.5 * Breath()), detail);
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, i.normal));
        float rim = pow(1 - facing, 3);
        float3 mirror = Mirror(reflect(view, i.normal));
        float2 across;
        float2 e = FaceEdge(i.at, i.dims, i.local, across) / i.glow.y;
        float d = min(e.x, e.y);
        float px = max(fwidth(d), 1e-5);
        float up = 0.6 + 0.4 * i.normal.y;
        float part = i.tint.a;
        float3 tint = i.tint.rgb;
        float light = i.glow.x;
        float3 color;
        if (part < 0.5) {
          // Beams: bright at both edges, darker core like a rod of glass.
          float edge = Beam(d, 0.0016, px);
          color = tint * (0.018 + 0.035 * up + edge * 0.9 + exp(-d * 330) * 0.22 + rim * 0.14) * light + mirror * 0.45;
        } else if (part < 1.5) {
          // Fittings: dark metal, a bright outline, a finer one inside and a rivet.
          float inner = Beam(abs(d - 0.013), 0.0009, px);
          float edge = Beam(d, 0.0022, px);
          float2 m = abs(across - 0.5) * 2;
          float rivet = length((across - 0.5) * 0.08) - 0.007;
          float dot1 = Beam(abs(rivet), 0.0012, px);
          color = float3(0.004, 0.006, 0.011) + tint * (0.008 + 0.016 * up + exp(-d * 190) * 0.22 + rim * 0.10) * light + mirror * 0.6;
          color += lerp(tint, 1, 0.35) * edge * 1.05 * light + tint * (inner * 0.4 + dot1 * 0.35) * light;
        } else if (part < 2.5) {
          // Latches, golden.
          float edge = Beam(d, 0.0018, px);
          color = i.ink * (0.03 + 0.06 * up + edge * 0.8 + exp(-d * 260) * 0.2) * (0.6 + 0.4 * light) + mirror * 0.4;
        } else color = lerp(tint, i.ink, 0.65) * 0.9 * light;
        return float4(Fog(color, i.world), 1);
      }
      ENDHLSL
    }
  }
}
