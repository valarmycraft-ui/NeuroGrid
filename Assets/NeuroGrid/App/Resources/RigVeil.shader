// Darkens the view for jumps, and its edges while gliding, which prevents motion sickness for many people.
Shader "NeuroGrid/RigVeil" {
  SubShader {
    Tags { "Queue" = "Overlay+900" }
    Pass {
      ZWrite Off
      ZTest Always
      Cull Off
      Blend SrcAlpha OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float _Dark, _Tunnel;
      struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.dir = vertex.xyz;
        o.pos = mul(UNITY_MATRIX_P, float4(vertex.xyz, 1));
        o.pos.z = 0.5 * o.pos.w;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float edge = smoothstep(0.86, 0.62, -normalize(i.dir).z);
        return float4(0, 0, 0, 1 - pow(saturate(1 - max(_Dark, _Tunnel * edge)), 2.2));
      }
      ENDHLSL
    }
  }
}
