// Polished dark stone that mirrors the hall, with lines of light in its joints.
Shader "NeuroGrid/Floor" {
  Properties {
    _Center ("Middle of the room (x, z), radius of its circle, light", Vector) = (0, 0, 5, 1)
    _Lines ("Joints", Color) = (0.12, 0.5, 0.75, 1)
    _Glow ("Light", Float) = 1
  }
  SubShader {
    // Nothing is below the floor, but it hides what is behind it, so it writes its depth.
    Tags { "Queue" = "Geometry+20" "RenderType" = "Opaque" }
    Pass {
      Cull Back
      HLSLPROGRAM
      #pragma target 4.5
      #pragma vertex vert
      #pragma fragment frag
      #include "NeuroGrid.hlsl"
      float4 _Center, _Lines;
      float _Glow;
      struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; };
      v2f vert(float4 vertex : POSITION) {
        v2f o;
        o.world = mul(unity_ObjectToWorld, vertex).xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
        return o;
      }
      float4 frag(v2f i) : SV_Target {
        float2 at = i.world.xz;
        float3 to = i.world - _WorldSpaceCameraPos;
        float away = length(to);
        float3 view = to / away;
        float2 px = fwidth(at);
        float p1 = max(px.x, px.y);

        // Slabs of 1.2 m, every one tilted by a hair, so that the mirrored light breaks at the joints.
        float2 slab = at / 1.2;
        float2 id = floor(slab);
        float2 r = float2(Hash(id), Hash(id + 41)) - 0.5;
        float calm = saturate(1 - p1 * 1.5);
        float3 n = normalize(float3(r.x * 0.022 * calm, 1, r.y * 0.022 * calm));
        float3 mirrored = reflect(view, n);
        mirrored.y = abs(mirrored.y);
        float fresnel = 0.12 + 0.88 * pow(1 - saturate(-view.y), 4);
        float3 color = float3(0.0026, 0.0036, 0.0075) * (0.75 + 0.5 * Hash(id + 7));
        // Light that is smeared upwards and downwards, as on wet stone.
        color += Hall(mirrored, 0.55) * fresnel * 0.85;

        float2 joint = abs(frac(slab - 0.5) - 0.5) * 1.2;
        float2 lines = float2(Beam(joint.x, 0.0035, px.x), Beam(joint.y, 0.0035, px.y)) * (1 - smoothstep(0.25, 0.8, px / 1.2));
        float near = exp(-away * 0.10);
        color += _Lines.rgb * max(lines.x, lines.y) * 0.16 * near * _Glow;

        // Pulses run along some of the joints.
        float2 lane = floor(slab + 0.5);
        float2 speed = float2(Hash(lane.x + 3.1), Hash(lane.y + 8.7));
        float2 run = frac(at.yx * 0.055 * (speed > 0.5 ? 1 : -1) + speed * 17 + _NgTime * _NgLife * (0.035 + 0.05 * speed));
        float2 pulse = pow(run, 14) * step(0.62, frac(speed * 7.7)) * lines;
        color += (pulse.x * CYAN + pulse.y * VIOLET) * 1.1 * near * _Glow;

        // Circles around the middle of the room.
        float2 c = at - _Center.xy;
        float radius = length(c);
        float ring = Beam(abs(radius - _Center.z), 0.012, p1) + 0.5 * Beam(abs(radius - _Center.z * 0.94), 0.005, p1) + 0.4 * Beam(abs(radius - _Center.z * 0.42), 0.006, p1);
        float angle = atan2(c.y, c.x) / 6.2831853;
        float tick = Beam(abs(frac(angle * 72) - 0.5) / 72 * 6.2831853 * radius, 0.006, p1) * Beam(abs(radius - _Center.z * 0.97), 0.05, p1);
        float sweep = pow(frac(angle * 2 + _NgTime * _NgLife * 0.03), 6);
        color += (lerp(CYAN, GOLD, 0.0) * (ring * (0.28 + 0.7 * sweep) + tick * 0.3) + VIOLET * exp(-abs(radius - _Center.z) * 5) * 0.02) * _Center.w * _Glow;

        float f = away * 0.021;
        return float4(lerp(Hall(float3(view.x, 0.004, view.z), 1), color, exp(-f * f)), 1);
      }
      ENDHLSL
    }
  }
}
