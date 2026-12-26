// Where a ray ends: a ring with a point, filled while the trigger is down. Dark around it, so that it shows on bright things too.
Shader "NeuroGrid/RigDot" {
  SubShader {
    Tags { "Queue" = "Transparent+101" }
    Pass {
      ZWrite Off
      ZTest Always
      Cull Off
      Blend SrcAlpha OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      float4 _Line;
      float _Down;
      struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.uv = uv;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float r = length(i.uv);
        float soft = fwidth(r) + 0.02;
        float ring = 1 - smoothstep(0.09, 0.09 + soft, abs(r - 0.66));
        float middle = 1 - smoothstep(lerp(0.2, 0.5, _Down), lerp(0.2, 0.5, _Down) + soft, r);
        float shape = max(ring, middle);
        float dark = 0.55 * (1 - smoothstep(0.7, 1, r));
        return float4(_Line.rgb * shape, max(shape, dark));
      }
      ENDHLSL
    }
  }
}
