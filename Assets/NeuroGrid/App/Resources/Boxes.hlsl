// Many boxes of one make. Must match Boxes.cs and the meshes in Shapes.cs.
#include "NeuroGrid.hlsl"

struct Box {
  float3 at; float glow;
  float3 size; float fill;
  float4 turn;
  float3 tint; float open;
  float3 ink; float icon;
  float hot, chosen, meant, sign;
};
StructuredBuffer<Box> _Boxes;
StructuredBuffer<int> _Order;
float4x4 _ToWorld;
float _Appear, _Sorted;

struct Corner {
  float3 unit : POSITION;
  float3 normal : NORMAL;
  float4 offset : TEXCOORD0; // metres, part
  float4 share : TEXCOORD1;
  float4 length : TEXCOORD2;
  float3 corner : TEXCOORD3;
  uint instance : SV_InstanceID;
};

Box BoxOf(uint instance) { return _Boxes[_Sorted > 0.5 ? (uint)_Order[instance] : instance]; }

float3 Rotate(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }
float3 Unrotate(float4 q, float3 v) { return Rotate(float4(-q.xyz, q.w), v); }

// Boxes rise one after the other, told apart by where they stand.
float Rise(Box box) {
  if (_Appear >= 1) return 1;
  float late = Hash(floor(box.at.xz * 7.3) + floor(box.at.y * 5.1));
  float t = saturate(_Appear * 1.7 - late * 0.7);
  return 1 - pow(1 - t, 3);
}

float3 ToWorld(Box box, float3 local) {
  return mul(_ToWorld, float4(box.at + Rotate(box.turn, local) * Rise(box), 1)).xyz;
}
float3 WayToWorld(Box box, float3 way) { return normalize(mul((float3x3)_ToWorld, Rotate(box.turn, way))); }

// The eye as the box sees it, for looking inside.
float3 EyeIn(Box box) {
  float3x3 m = (float3x3)_ToWorld;
  float s2 = dot(m._m00_m10_m20, m._m00_m10_m20);
  float3 inParent = mul(transpose(m), _WorldSpaceCameraPos - _ToWorld._m03_m13_m23) / s2;
  return Unrotate(box.turn, inParent - box.at) / max(Rise(box), 0.001);
}

// Distance from the edges of a face, in both of its directions.
float2 FaceEdge(float3 at, float3 dims, float3 normal, out float2 across) {
  float3 n = abs(normal);
  float2 a = n.x > 0.5 ? at.zy : n.y > 0.5 ? at.xz : at.xy;
  float2 s = n.x > 0.5 ? dims.zy : n.y > 0.5 ? dims.xz : dims.xy;
  across = a / max(s, 1e-5);
  return min(a, s - a);
}

// The lid turns around its edge at the back. From 1 to 2 it folds into that edge and is gone.
static const float LID = 0.092, SEAM = 0.006;
float3 TurnLid(float3 p, float3 size, float detail, float open) {
  float angle = min(open, 1) * 1.83;
  float s = sin(angle), c = cos(angle);
  float2 hinge = float2(size.y - LID * detail, size.z * 0.5);
  float2 v = p.yz - hinge;
  p.y = hinge.x + v.x * c - v.y * s;
  p.z = hinge.y + v.x * s + v.y * c;
  p.yz = lerp(p.yz, hinge, saturate(open - 1));
  return p;
}
float CrateDetail(float3 size) { return saturate(min(size.x, min(size.y, size.z)) / 0.4); }

float Breath() { return lerp(1, 0.75 + 0.25 * sin(_NgTime * 3.2), _NgLife); }
