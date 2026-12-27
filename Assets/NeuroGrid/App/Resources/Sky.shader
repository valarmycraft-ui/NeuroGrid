// The hall of data around everything, see Hall() in NeuroGrid.hlsl.
Shader "NeuroGrid/Sky" {
  SubShader {
    // After everything solid, so that only what can be seen of it is calculated.
    Tags { "Queue" = "Geometry+400" }
    Pass {
      ZWrite Off
      Cull Off
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.dir = vertex.xyz;
        o.pos = mul(UNITY_MATRIX_P, float4(mul((float3x3)UNITY_MATRIX_V, vertex.xyz), 1));
        // As far away as possible: 0 on reversed-Z (D3D11/Vulkan), w on OpenGL Core.
#if UNITY_REVERSED_Z
        o.pos.z = 0;
#else
        o.pos.z = o.pos.w;
#endif
        return o;
      }
      float4 frag(v2f i) : SV_Target { return float4(Hall(normalize(i.dir), 0), 1); }
      ENDHLSL
    }
  }
}
