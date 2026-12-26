// Text from the distance fields of TextMeshPro. Its own shader takes one sample per pixel and has no smaller versions of the atlas, so small
// letters crawl in a headset. This one takes four, placed for the way the letters lie on the screen.
Shader "NeuroGrid/Letters" {
  Properties {
    _MainTex ("Atlas", 2D) = "white" {}
    _TextureWidth ("Width", Float) = 1024
    _TextureHeight ("Height", Float) = 1024
    _GradientScale ("Texels from the middle of the field to its end", Float) = 10
    _Test ("Depth test", Float) = 4
    _Fade ("Opacity", Float) = 1
    _Clip ("Visible part", Vector) = (-100, -100, 100, 100)
    _Bold ("Bolder", Float) = 0.12
    // TextMeshPro reads these to find out how much room letters need around them.
    _FaceColor ("", Color) = (1, 1, 1, 1)
    _FaceDilate ("", Float) = 0.3
    _OutlineWidth ("", Float) = 0
    _OutlineSoftness ("", Float) = 0
    _WeightNormal ("", Float) = 0
    _WeightBold ("", Float) = 0.5
    _ScaleRatioA ("", Float) = 1
  }
  SubShader {
    Tags { "Queue" = "Transparent+30" "IgnoreProjector" = "True" }
    Pass {
      ZWrite Off
      ZTest [_Test]
      Cull Off
      Blend One OneMinusSrcAlpha
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      sampler2D _MainTex;
      float4 _FaceColor, _Clip;
      float _TextureWidth, _TextureHeight, _GradientScale, _Fade, _Bold;
      struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 at : TEXCOORD1; float4 color : COLOR; };
      v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.uv = uv;
        o.at = vertex.xy;
        o.color = color * _FaceColor;
        o.color.a *= _Fade;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        clip(float4(i.at - _Clip.xy, _Clip.zw - i.at));
        float2 dx = ddx(i.uv), dy = ddy(i.uv);
        float2 size = float2(_TextureWidth, _TextureHeight);
        // Texels per pixel, and by how much the field changes from one pixel to the next.
        float texels = 0.5 * (length(dx * size) + length(dy * size));
        float change = max(texels / (2 * _GradientScale), 1e-4);
        float edge = 0.5 - _Bold * 0.1 - min(change, 0.5) * 0.10;
        float4 field = float4(
          tex2Dlod(_MainTex, float4(i.uv + dx * 0.125 + dy * 0.375, 0, 0)).a, tex2Dlod(_MainTex, float4(i.uv - dx * 0.375 + dy * 0.125, 0, 0)).a,
          tex2Dlod(_MainTex, float4(i.uv + dx * 0.375 - dy * 0.125, 0, 0)).a, tex2Dlod(_MainTex, float4(i.uv - dx * 0.125 - dy * 0.375, 0, 0)).a);
        float shown = dot(saturate((field - edge) / (change * 0.75) + 0.5), 0.25) * i.color.a;
        return float4(i.color.rgb * shown, shown);
      }
      ENDHLSL
    }
  }
}
