// The outline two hands pull a crate to, seen from above: brackets where it has to go, arrows on the way there, and light that runs around it
// the closer it gets. Lies on a plate of 1 x 1 that is a little larger than the goal.
Shader "NeuroGrid/MiniFrame" {
  Properties {
    _Tint ("Colour", Color) = (0.29, 0.87, 1, 1)
    _Plate ("Size of the plate, and of the goal", Vector) = (1, 1, 0.8, 0.8)
    _Now ("Size at the moment", Vector) = (0.5, 0.5, 0, 0)
    _Progress ("From 0 to 1", Float) = 0
    _Wait ("1 while something is being prepared", Float) = 0
    _Fade ("Opacity", Float) = 1
  }
  SubShader {
    Tags { "Queue" = "Transparent-5" "RenderType" = "Transparent" }
    Pass {
      Cull Off
      ZWrite Off
      Blend One One
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Tint, _Plate, _Now;
      float _Progress, _Wait, _Fade;
      struct v2f { float4 pos : SV_POSITION; float2 at : TEXCOORD0; float3 world : TEXCOORD1; };
      v2f vert(float4 vertex : POSITION, float2 uv : TEXCOORD0) {
        v2f o;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        o.at = (uv - 0.5) * _Plate.xy;
        return o;
      }
      // Distance to the outline of a box with round corners, negative inside.
      float Around(float2 p, float2 size, float r) {
        float2 q = abs(p) - size * 0.5 + r;
        return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
      }
      float4 frag(v2f i) : SV_Target {
        float2 p = i.at, goal = _Plate.zw;
        float px = max(length(fwidth(p)) * 0.7, 1e-5);
        float d = Around(p, goal, 0.03);
        // Brackets at the four corners.
        float2 c = goal * 0.5 - abs(p);
        float corner = step(max(c.x, c.y), 0.16) ;
        float3 color = _Tint.rgb * (Beam(abs(d), 0.0045, px) * corner * 0.9 + Beam(abs(d), 0.0016, px) * 0.35);
        // The light starts in the middle of both sides, where the hands are, and meets in front and in the back.
        float turn = abs(atan2(p.y / goal.y, abs(p.x) / goal.x)) / 1.5707963;
        float lit = saturate((_Progress * 1.02 - turn) * 40) * step(0.001, _Progress);
        color += lerp(_Tint.rgb, 1, 0.3) * lit * (Beam(abs(d), 0.007, px) * 1.2 + exp(-abs(d) * 55) * 0.25);
        // Something is being prepared: a piece of light goes around.
        float round = atan2(p.y / goal.y, p.x / goal.x) / 6.2831853;
        float head = frac(round - _NgTime * 0.45 * _NgLife);
        color += _Tint.rgb * _Wait * (Beam(abs(d), 0.007, px) + exp(-abs(d) * 45) * 0.2) * lerp(0.6, head * head * 1.4, _NgLife);
        // Arrows between where it is and where it has to go.
        float away = (goal.x - _Now.x) * 0.5;
        float x = abs(p.x) - _Now.x * 0.5;
        float along = away > 0 ? x : -x;
        float room = abs(away);
        if (room > 0.02 && along > 0 && along < room && abs(p.y) < 0.07) {
          float cell = frac((along + abs(p.y) * 0.8) / 0.045 - _NgTime * 1.4 * _NgLife);
          float arrow = smoothstep(0.32, 0.22, abs(cell - 0.5));
          color += _Tint.rgb * arrow * smoothstep(0, 0.02, along) * smoothstep(0, 0.02, room - along) * smoothstep(0.07, 0.05, abs(p.y)) * 0.55 * (1 - _Wait);
        }
        float fog = exp(-pow(length(i.world - _WorldSpaceCameraPos) * 0.017, 2));
        return float4(color * _Fade * fog, 0);
      }
      ENDHLSL
    }
  }
}
