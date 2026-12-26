// Dark metal with slanted, glowing edges.
Shader "NeuroGrid/Block" {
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
        nointerpolation float glow : TEXCOORD6;
      };
      v2f vert(Corner v) {
        Box box = BoxOf(v.instance);
        float detail = saturate(min(box.size.x, min(box.size.y, box.size.z)) / 0.03);
        float3 p = v.unit * box.size + v.offset.xyz * detail;
        v2f o;
        o.world = ToWorld(box, p);
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        if (box.size.y <= 0) o.pos = 0;
        o.dims = v.share.xyz * box.size + v.length.xyz * detail;
        o.at = v.corner * o.dims;
        o.local = v.normal;
        o.normal = WayToWorld(box, v.normal);
        o.tint = float4(lerp(box.tint, 1, box.chosen * 0.4), v.offset.w);
        o.glow = max(0, 1 + box.glow + box.hot * 0.7 + box.meant * 0.5 * Breath()) + (1 - _Appear) * 2 * step(_Appear, 0.999);
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, i.normal));
        float3 mirror = Mirror(reflect(view, i.normal)) * (0.12 + 0.75 * pow(1 - facing, 4));
        float3 color;
        if (i.tint.a > 0.5) {
          color = i.tint.rgb * (0.42 + 0.3 * facing) * i.glow + mirror;
        } else {
          float2 across;
          float2 e = FaceEdge(i.at, i.dims, i.local, across);
          float d = min(e.x, e.y);
          float shade = 0.55 + 0.45 * i.normal.y;
          // A second line just inside the edge, and light that spreads from it.
          float px = max(fwidth(d), 1e-5);
          float inner = Beam(abs(d - 0.012), 0.0008, px) * step(0.05, min(i.dims.x + i.dims.y + i.dims.z - max(i.dims.x, max(i.dims.y, i.dims.z)), 1));
          // Narrow faces would be filled with it, so it reaches less far there.
          float broad = clamp(min(i.dims.x > 1e-3 ? i.dims.x : 1, min(i.dims.y > 1e-3 ? i.dims.y : 1, i.dims.z > 1e-3 ? i.dims.z : 1)) * 6, 0.12, 1);
          float spread = exp(-d * 34 / broad) * 0.10 + exp(-d * 7 / broad) * 0.012;
          color = float3(0.0035, 0.0055, 0.0105) * (0.7 + shade) + mirror + i.tint.rgb * (inner * 0.16 + spread) * i.glow;
        }
        return float4(Fog(color, i.world), 1);
      }
      ENDHLSL
    }
  }
}
