// The shining strips of the gloves.
Shader "NeuroGrid/Cyberglove Light" {
  Properties {
    _BaseColor ("Base Color", Color) = (0.1, 0.56, 0.69, 1)
    // Always, or Equal to be drawn only over boards. See Look.Over.
    [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
  }
  SubShader {
    Tags { "RenderType" = "Opaque" }
    Pass {
      Stencil {
        Ref 1
        Comp [_StencilComp]
      }
      HLSLPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      half4 _BaseColor;
      float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }
      half4 frag() : SV_Target { return half4(_BaseColor.rgb, 1); }
      ENDHLSL
    }
  }
}
