// Dark, polished metal for arches, columns and other real meshes. What has alpha in its vertex colour shines in _Tint.
Shader "NeuroGrid/Metal" {
  Properties {
    _Tint ("Light", Color) = (0.28, 0.87, 1, 1)
    _Base ("Metal", Color) = (0.07, 0.085, 0.12, 1)
    _Glow ("How bright the light is", Float) = 1
    _StencilComp ("8 always, 3 only on boards, see Look.Over", Float) = 8
  }
  SubShader {
    Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
    Stencil { Ref 1 ReadMask 1 Comp [_StencilComp] }
    Pass {
      Cull Back
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Tint, _Base;
      float _Glow;
      struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float light : TEXCOORD2; };
      v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float4 color : COLOR) {
        v2f o;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        o.normal = UnityObjectToWorldNormal(normal);
        o.light = color.a;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float3 n = normalize(i.normal);
        float3 view = normalize(i.world - _WorldSpaceCameraPos);
        float facing = saturate(-dot(view, n));
        float3 color = _Base.rgb * (0.35 + 0.4 * saturate(n.y) + 0.25 * saturate(-n.y) + 0.35 * facing);
        // Two lamps that are not there: cyan from one side, violet from the other, and gold from the ground.
        color += _Base.rgb * (CYAN * saturate(dot(n, float3(-0.7, 0.4, -0.55))) * 1.1 + VIOLET * saturate(dot(n, float3(0.8, 0.2, 0.5))) * 1.8 + GOLD * saturate(-n.y * 0.6 + 0.3) * exp(-max(i.world.y, 0) * 1.4) * 1.2);
        color += Mirror(reflect(view, n)) * (0.12 + 0.7 * pow(1 - facing, 4));
        color = lerp(color, _Tint.rgb * _Glow, saturate(i.light));
        return float4(Fog(color, i.world), 1);
      }
      ENDHLSL
    }
  }
}
