// The shape of the chamber of the Matrix Warp and the order in which its cells come and go, for the chamber itself and for its dust.
#ifndef NEUROGRID_WARP_INCLUDED
#define NEUROGRID_WARP_INCLUDED
#include "NeuroGrid.hlsl"

static const float WALL_AWAY = 6.5, WALL_AROUND = 40.8407, CEILING = 8;
static const float COLUMNS = 116; // as many cells around as make them square
static const int FLOOR = 0, WALL = 1, TOP = 2;

float4 _Gate;
float _Close, _Reveal;

struct Hit {
  int kind;
  float away, pixel;
  float3 at;
  // Place on the wall unrolled, or on the floor.
  float2 flat;
  // The cell: its size, middle, a random number, and how far its edge is, from 0 to 0.5 of its size.
  float cell, seed, edge;
  float3 middle;
};

Hit Cast(float3 eye, float3 way, float spread) {
  Hit hit;
  float2 e = eye.xz, d = way.xz;
  float a = max(dot(d, d), 1e-6), b = dot(e, d), c = dot(e, e) - WALL_AWAY * WALL_AWAY;
  float wall = (-b + sqrt(max(b * b - a * c, 0))) / a;
  float level = way.y < 0 ? -eye.y / min(way.y, -1e-5) : (CEILING - eye.y) / max(way.y, 1e-5);
  float2 id;
  if (level < wall) {
    hit.kind = way.y < 0 ? FLOOR : TOP;
    hit.away = level;
    hit.at = eye + way * level;
    hit.flat = hit.at.xz;
    hit.cell = hit.kind == FLOOR ? 0.3 : 0.7;
    id = floor(hit.flat / hit.cell);
    float2 m = (id + 0.5) * hit.cell;
    hit.middle = float3(m.x, hit.at.y, m.y);
    hit.pixel = max(spread * level / max(abs(way.y), 0.12), 1e-4);
  } else {
    hit.kind = WALL;
    hit.away = wall;
    hit.at = eye + way * wall;
    float around = atan2(hit.at.x, hit.at.z) / 6.2831853;
    hit.flat = float2(around * WALL_AROUND, hit.at.y);
    hit.cell = WALL_AROUND / COLUMNS;
    id = floor(hit.flat / hit.cell);
    float2 m = (id + 0.5) * hit.cell;
    float turn = m.x / WALL_AWAY;
    hit.middle = float3(sin(turn) * WALL_AWAY, m.y, cos(turn) * WALL_AWAY);
    hit.pixel = max(spread * wall, 1e-4);
  }
  hit.seed = Hash(id + hit.kind * 57);
  float2 q = 0.5 - abs(hit.flat / hit.cell - id - 0.5);
  hit.edge = min(q.x, q.y);
  return hit;
}

// When a cell goes, from 0 to 1: first around the portal, last behind the user, and never all neighbours at once.
float Turn(float3 at, float seed) {
  float side = abs(atan2(at.x, at.z)) / 3.14159265;
  return saturate(side * 0.55 + saturate(at.y / CEILING) * 0.12 + seed * 0.33);
}
// How far the chamber has taken the place of the world there: 0 not at all, 1 completely.
float AgeOf(float turn) {
  const float SPAN = 0.42;
  return min(saturate((_Close * (1 + SPAN) - turn) / SPAN), 1 - saturate((_Reveal * (1 + SPAN) - turn) / SPAN));
}
float Age(Hit hit) {
  return AgeOf(Turn(hit.middle, hit.seed));
}
#endif
