// Rings that wander over the floor from the middle outwards while DataScan searches.
Shader "NeuroGrid/ScanWave" {
  Properties {
    _Strength ("Strength", Float) = 0
    _Phase ("Where the rings are, 0 to 1", Float) = 0
  }
  SubShader {
    Tags { "Queue" = "Transparent-10" }
    Pass {
      ZWrite Off
      Cull Off
      Blend One One
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float _Strength, _Phase;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.at = vertex.xz * 2;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float r = length(i.at);
        // Two rings on their way: a sharp front, and a fading tail towards the middle.
        float behind = frac((_Phase - r) * 2);
        float edge = max(fwidth(r) * 2, 0.004);
        float front = 1 - smoothstep(0, edge * 2, min(behind, 1 - behind) * 0.5);
        float tail = pow(1 - behind, 5) * 0.16;
        // Short marks along the front, as on an instrument.
        float angle = atan2(i.at.y, i.at.x) * 57.29578;
        float marks = step(frac(angle / 6), 0.5);
        float fade = smoothstep(0.02, 0.12, r) * (1 - smoothstep(0.35, 1, r));
        float light = (front * (0.35 + 0.3 * marks) + tail) * fade * _Strength;
        return float4(float3(0.066, 0.737, 1) * light * 0.5, 0);
      }
      ENDHLSL
    }
  }
}
