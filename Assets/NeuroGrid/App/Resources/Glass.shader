// See-through boxes, for the boards of shelves and the like. The nearer faces only.
Shader "NeuroGrid/Glass" {
  SubShader {
    Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" }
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
        float3 at : TEXCOORD1;
        nointerpolation float3 dims : TEXCOORD2;
        nointerpolation float3 normal : TEXCOORD3;
        nointerpolation float3 local : TEXCOORD4;
        nointerpolation float4 tint : TEXCOORD5;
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
        o.tint = float4(box.tint, v.offset.w);
        o.glow = max(0, 1 + box.glow + box.hot * 0.8 + box.meant * 0.5 * Breath()) * smoothstep(0, 0.6, _Appear);
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, i.normal));
        float rim = pow(1 - facing, 4);
        float3 mirror = Mirror(reflect(view, i.normal)) * (0.10 + 0.6 * rim);
        float2 across;
        float2 e = FaceEdge(i.at, i.dims, i.local, across);
        float d = min(e.x, e.y);
        float3 color = i.tint.rgb * (0.02 + exp(-d * 22) * 0.16 + rim * 0.08) + mirror * 0.7;
        float alpha = 0.26 + 0.2 * rim;
        if (i.tint.a > 0.5) (color = i.tint.rgb * 0.75, alpha = 0.7);
        float fog = exp(-pow(length(i.world - _WorldSpaceCameraPos) * 0.017, 2));
        return float4(color * i.glow * fog, alpha * saturate(i.glow) * fog);
      }
      ENDHLSL
    }
  }
}
