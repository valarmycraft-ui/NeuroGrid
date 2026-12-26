// The ray of a hand: a fine tube that never gets thinner than the headset can show. Fades out if it meets nothing.
Shader "NeuroGrid/RigRay" {
  SubShader {
    Tags { "Queue" = "Transparent+100" }
    Pass {
      ZWrite Off
      Blend SrcAlpha OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float4 _Line;
      float _Length; // 1: fades out to its end
      struct v2f { float4 pos : SV_POSITION; float along : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0) {
        v2f o;
        float3 middle = mul(unity_ObjectToWorld, float4(0, 0, vertex.z, 1)).xyz;
        float3 side = normalize(mul((float3x3)unity_ObjectToWorld, float3(normal.xy, 0)));
        float away = distance(middle, _WorldSpaceCameraPos);
        o.pos = mul(UNITY_MATRIX_VP, float4(middle + side * max(0.0009, away * 0.0009), 1));
        o.along = uv.y;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        // Begins softly before the finger.
        float start = smoothstep(0, 0.04, i.along);
        return float4(_Line.rgb, _Line.a * start * lerp(1, pow(1 - i.along, 1.5), _Length));
      }
      ENDHLSL
    }
  }
}
