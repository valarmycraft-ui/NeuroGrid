// The way of light on the floor from the desk to a gate. On Shapes.Plate, its z leading to the gate.
Shader "NeuroGrid/HubBeam" {
  Properties {
    _Tint ("Colour", Color) = (0.28, 0.87, 1, 1)
    _Size ("Width and length", Vector) = (0.7, 2.4, 0, 0)
    _On ("The gate is open", Range(0, 1)) = 1
    _Meant ("The user means it", Range(0, 1)) = 0
  }
  SubShader {
    Tags { "Queue" = "Transparent-20" }
    Pass {
      ZWrite Off
      Blend One One
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Tint;
      float2 _Size;
      float _On, _Meant;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.pos = UnityObjectToClipPos(vertex);
        o.at = float2(vertex.x, vertex.z + 0.5) * _Size;
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float x = abs(i.at.x), z = i.at.y;
        float2 px = max(fwidth(i.at), 1e-4);
        float ends = smoothstep(0, 0.5, z) * smoothstep(0, 0.25, _Size.y - z);
        float time = _NgTime * _NgLife;
        float rails = Beam(abs(x - _Size.x * 0.36), 0.006, px.x);
        // Three lanes, each with its own packets. They run towards the gate, and more of them if it is meant.
        float lane = floor(i.at.x / 0.12 + 0.5);
        float inLane = Beam(abs(i.at.x - lane * 0.12), 0.008, px.x) * step(abs(lane), 1.5);
        float run = frac(z * 0.42 - time * (0.16 + 0.05 * lane) + Hash(lane + 9));
        float packet = pow(run, 10) * inLane;
        // Arrows on the floor for the one that is meant.
        float2 a = float2(x, frac(z / 0.45) * 0.45);
        float arrow = Beam(abs(a.y + a.x * 0.9 - 0.26), 0.014, px.y + px.x) * step(x, 0.17) * _Meant;
        float light = rails * (0.22 + 0.5 * _Meant) + packet * (0.7 + 0.6 * _Meant) + arrow * (0.55 + 0.45 * sin(time * 4 - z * 3)) + exp(-x * 9) * 0.05 * (0.4 + _Meant);
        return float4(_Tint.rgb * light * ends * _On, 0);
      }
      ENDHLSL
    }
  }
}
