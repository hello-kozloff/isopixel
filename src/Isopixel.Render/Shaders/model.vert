#version 450
// Skinned model instances, vertex-pulled from storage buffers (no vertex or index buffers).
// Model space: meters, Y up, faces +Z (glTF). Game space: x = model Z, y = model X, z = model Y (right-handed, z up).
// The projection is the iso projection of Isopixel.Core.Iso.IsoProjection applied to a game-space offset from the entity's
// ground point, so meshes line up with sprites: 1 tile = 1 m, one meter of height = 39.19 px.

struct Vertex {
    vec3 pos;
    uint color;     // RGBA8, sRGB encoded
    vec3 normal;
    uint joints;    // four joint indices, one per byte
    vec4 weights;
};

struct Instance {
    vec2 base;      // screen position (art pixels) of the entity's ground point
    float depth;    // depth key of the entity (IsoProjection.DepthKey)
    float yaw;      // rotation about game z, radians
    uint frameA;    // palette frames to blend (absolute frame indices)
    uint frameB;
    float blend;
    uint tint;      // RGBA8, sRGB encoded
};

layout(std430, set = 0, binding = 0) readonly buffer Vertices { Vertex vertices[]; };
layout(std430, set = 0, binding = 1) readonly buffer Indices { uint indices[]; };
layout(std430, set = 0, binding = 2) readonly buffer Palette { mat4 palette[]; };
layout(std430, set = 0, binding = 3) readonly buffer Instances { Instance instances[]; };

layout(push_constant) uniform Push {
    vec2 origin;       // art pixel position of the viewport top-left
    vec2 viewport;     // device pixels
    float zoom;        // device pixels per art pixel
    float depthScale;  // 1 / IsoProjection.DEPTH_RANGE
    float depthBias;   // subtracted from every depth key
    uint jointCount;
} pc;

layout(location = 0) out vec3 vNormal;
layout(location = 1) out vec4 vColor;
layout(location = 2) out vec2 vArt; // art pixel position, for the dithered fade

const float PX_PER_METER_HEIGHT = 39.1918;  // IsoProjection.MESH_HEIGHT_PX
const float DEPTH_PER_METER = 2.0;          // depth keys per meter toward the camera, inside one entity
const vec3 TO_CAMERA = vec3(0.612372, 0.612372, 0.5); // unit vector from the scene toward the camera, game space

void main() {
    Vertex v = vertices[indices[gl_VertexIndex]];
    Instance inst = instances[gl_InstanceIndex];

    mat4 skin = mat4(0.0);
    for (int k = 0; k < 4; k++) {
        float w = v.weights[k];
        if (w <= 0.0) continue;
        uint j = (v.joints >> (8u * uint(k))) & 255u;
        mat4 a = palette[inst.frameA * pc.jointCount + j];
        mat4 b = palette[inst.frameB * pc.jointCount + j];
        skin += w * (a * (1.0 - inst.blend) + b * inst.blend);
    }

    vec3 p = (skin * vec4(v.pos, 1.0)).xyz;
    vec3 n = mat3(skin) * v.normal;
    vec3 g = vec3(p.z, p.x, p.y);
    vec3 gn = vec3(n.z, n.x, n.y);

    float c = cos(inst.yaw);
    float s = sin(inst.yaw);
    vec3 r = vec3(c * g.x - s * g.y, s * g.x + c * g.y, g.z);
    vec3 rn = vec3(c * gn.x - s * gn.y, s * gn.x + c * gn.y, gn.z);

    vec2 pos = inst.base + vec2((r.x - r.y) * 32.0, (r.x + r.y) * 16.0 - r.z * PX_PER_METER_HEIGHT);
    vec2 ndc = ((pos - pc.origin) * pc.zoom) / pc.viewport * 2.0 - 1.0;
    float depth = inst.depth + dot(r, TO_CAMERA) * DEPTH_PER_METER;
    gl_Position = vec4(ndc, clamp((depth - pc.depthBias) * pc.depthScale, 0.0, 1.0), 1.0);

    vNormal = rn;
    vArt = pos;
    vColor = unpackUnorm4x8(v.color) * unpackUnorm4x8(inst.tint);
}
