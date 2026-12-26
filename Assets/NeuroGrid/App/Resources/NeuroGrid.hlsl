// Shared by all shaders of NeuroGrid. Colours are linear here.
#ifndef NEUROGRID_INCLUDED
#define NEUROGRID_INCLUDED
#include "UnityCG.cginc"

// Seconds, and 0 if nothing may move for its own sake.
float _NgTime, _NgLife;
sampler2D _NgIcons;

static const float3 CYAN = float3(0.067, 0.738, 1.0), GOLD = float3(1.0, 0.539, 0.133), VIOLET = float3(0.366, 0.144, 1.0), DARK = float3(0.0012, 0.003, 0.006);

float Hash(float n) { return frac(sin(n * 127.1) * 43758.5453); }
float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

// Far things melt into the dark.
float3 Fog(float3 color, float3 world) {
  float f = length(world - _WorldSpaceCameraPos) * 0.017;
  return lerp(DARK * 1.6, color, exp(-f * f));
}

// A line of light, `half` wide to each side, never thinner than about a pixel but fainter instead, so that it does not flicker.
float Beam(float d, float halfWidth, float pixel) {
  float w = max(halfWidth, pixel * 0.7);
  return saturate((w - d) / pixel + 0.5) * (halfWidth / w);
}

// Distance to the nearest line of a symbol, in 24ths of its width. `uv` from the lower left corner.
float IconDistance(float icon, float2 uv) {
  float2 cell = float2(fmod(icon, 16), floor(icon / 16));
  float inside = step(max(abs(uv.x - 0.5), abs(uv.y - 0.5)), 0.496);
  return 3 - 3 * inside * tex2D(_NgIcons, (cell + clamp(uv, 0.004, 0.996)) / float2(16, 8)).r;
}
// x: the lines, y: light around them. `pixel`: width of a pixel in uv.
float2 IconInk(float icon, float2 uv, float pen, float pixel) {
  float d = IconDistance(icon, uv);
  pixel = max(pixel * 24, 1e-4);
  float ink = saturate((0.82 + pen - d) / pixel + 0.5);
  float glow = saturate(1 - d / 3);
  return float2(ink, glow * glow);
}

float2 IconInk(float icon, float2 uv, float pen) { return IconInk(icon, uv, pen, length(fwidth(uv)) * 0.7); }

// What polished things reflect: bands of light at the height of the eyes, dark above and below.
float3 Mirror(float3 dir) {
  float band = exp(-abs(dir.y - 0.12) * 5);
  float side = 0.5 + 0.5 * sin(dir.x * 3.1 + dir.z * 2.3);
  float s = sin(dir.x * 13 + dir.z * 7);
  s *= s; s *= s; s *= s;
  float3 light = lerp(CYAN, VIOLET, side) * (0.10 + 0.9 * s) * band;
  light += GOLD * 0.35 * exp(-abs(dir.y + 0.35) * 7) * (0.4 + s);
  light += float3(0.03, 0.05, 0.10) * saturate(dir.y);
  return light;
}

// --- Pointed arches ---

// Below 0 inside an opening with the given half width whose arch begins at `foot`.
float Pointed(float2 p, float w, float foot) {
  p.x = abs(p.x);
  return p.y < foot ? p.x - w : length(float2(p.x + w * 0.9, p.y - foot)) - w * 1.9;
}

// The hall far away. `soft` blurs it, for the ground that mirrors it.
float3 Hall(float3 d, float soft) {
  float h = d.y;
  float around = atan2(d.x, d.z) / 6.2831853 + 0.5;
  float3 color = lerp(float3(0.0026, 0.0034, 0.0095), float3(0.0009, 0.0011, 0.004), saturate(h * 1.6));
  float up = max(h, 0);

  // Three rows of arches behind each other, the farthest ones first.
  [unroll] for (int row = 0; row < 3; row++) {
    float count = row == 0 ? 44 : row == 1 ? 26 : 14;
    float high = row == 0 ? 0.10 : row == 1 ? 0.21 : 0.44;
    float at = around * count + row * 0.37;
    float id = floor(at);
    float r = Hash(id + row * 17.0);
    // In units of the height: a cell is about 6.28 / count wide.
    float wide = 6.2831853 / count / 2;
    float2 p = float2((frac(at) - 0.5) * 2 * wide, up);
    float w = wide * 0.68;
    float foot = high - w * 1.65;
    float o = Pointed(p, w, foot);
    float px = max(fwidth(up), 0.0005) + soft * 0.02;
    float3 tone = r < 0.45 ? VIOLET : r < 0.8 ? CYAN * float3(1, 0.8, 0.9) : GOLD;
    float open = saturate(0.5 - o / px);
    // The highest row fades away instead of ending.
    float top = row == 2 ? 1 - smoothstep(high * 0.85, high * 1.25, up) : saturate((high * 1.16 - up) / px + 0.5);
    // Walls hide what is behind them.
    color = lerp(color, float3(0.0013, 0.0016, 0.0046) * (1 + row * 0.25), top * (1 - open) * 0.92);
    // Panes: bars, and light that rises from the ground.
    float bars = 1 - Beam(abs(abs(p.x) - w * 0.36), 0.0008, px) * 0.8;
    float rise = exp(-up * (row == 2 ? 8 : 14));
    color += tone * open * bars * rise * (row == 2 ? 0.035 : 0.10) * (0.4 + r);
    // The edges of the arches, brighter at the inner one.
    float thin = Beam(abs(o), 0.0011, px) * 0.5 + Beam(abs(o - w * 0.13), 0.0007, px) * 0.25;
    color += tone * thin * top * (row == 2 ? 0.55 : 0.4) * (0.35 + 0.65 * exp(-up * 3));
    // A rose window in the point of the arch: petals around a hub.
    if (row > 0) {
      float2 q = (p - float2(0, foot + w * 0.72)) / (w * 0.3);
      float r1 = length(q);
      float pq = px / (w * 0.3);
      float petal = abs(frac(atan2(q.y, q.x) / 6.2831853 * 8 + 0.25) - 0.5) / 8 * 6.2831853 * r1;
      float leaves = length(float2(petal, r1 - 0.66)) - 0.2;
      float window = Beam(abs(r1 - 1), 0.03, pq) + Beam(abs(leaves), 0.02, pq) * 0.6 + Beam(abs(r1 - 0.3), 0.02, pq) * 0.7;
      float glass = saturate(0.5 - leaves / pq) * 0.16 + saturate(0.5 - (r1 - 0.27) / pq) * 0.25;
      color += lerp(tone, r < 0.3 ? GOLD : VIOLET, 0.35) * (window * 0.38 + glass * (0.6 + 0.4 * sin(_NgTime * _NgLife * 0.5 + id * 2.4))) * top * step(r1, 1.2) * (row == 2 ? 0.8 : 1);
    }
  }

  // Data that falls in the dark above.
  float lanes = 210;
  float lane = around * lanes;
  float k = floor(lane);
  float seed = Hash(k + 5);
  if (seed > 0.45) {
    float px2 = fwidth(lane) + soft * 0.5;
    float x = abs(frac(lane) - 0.5);
    float drop = frac(up * (2.2 + seed * 3) + _NgTime * _NgLife * (0.03 + 0.05 * Hash(k + 9)) + seed * 31);
    float tail = drop * drop * drop * step(0.12, seed);
    float beads = 0.55 + 0.45 * step(0.45, frac(up * 160 + seed * 7));
    float3 tone2 = seed < 0.7 ? CYAN * float3(0.6, 1, 0.8) : seed < 0.86 ? VIOLET : GOLD;
    color += tone2 * Beam(x, 0.045, px2 * 0.6) * tail * beads * 0.34 * smoothstep(0.04, 0.2, up) * exp(-up * 1.9) * (1 - soft * 0.5);
  }
  // Ribs of the vault meet above.
  float rib = abs(frac(around * 14 + 0.5 + 2 * 0.37) - 0.5) / 14 * 6.28 * sqrt(saturate(1 - h * h));
  color += VIOLET * Beam(rib, 0.0012, fwidth(h) + 0.0006 + soft * 0.02) * 0.16 * smoothstep(0.45, 0.6, h) * (1 - smoothstep(0.8, 0.98, h));

  // Haze where the ground ends.
  color += lerp(VIOLET, CYAN, 0.5 + 0.5 * sin(around * 25.13)) * exp(-up * 22) * 0.04;
  return color;
}
#endif
