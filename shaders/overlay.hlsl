// CYBERPSYCHOSIS overlay shader.
// Every element is an instanced quad read from a structured buffer. The pixel shader picks a
// procedural pattern by mode. Output is premultiplied alpha; "additive" (P2.z) lowers the written
// alpha so the colour adds light instead of covering (premultiplied-additive trick).
// Keep mode numbers in sync with Cyberpsychosis.Core.Rendering.ShaderMode.

cbuffer Frame : register(b0)
{
    float2 Origin;      // top-left of this display in virtual-desktop pixels
    float2 Viewport;    // logical size of this display in pixels
    float  GlobalTime;
    float  GlobalAlpha; // master fade (used for safe shutdown fades)
    float2 Pad;
};

struct Instance
{
    float4 Rect;   // x, y, w, h (virtual-desktop px)
    float4 Color;  // straight rgba
    float4 Color2;
    float4 P;      // mode params
    float4 P2;     // x mode, y seed, z additive, w instance time
};

StructuredBuffer<Instance> Instances : register(t0);

struct VSOut
{
    float4 Pos : SV_Position;
    float2 Uv  : TEXCOORD0;
    nointerpolation uint Id : TEXCOORD1;
};

VSOut VSMain(uint vid : SV_VertexID, uint iid : SV_InstanceID)
{
    Instance it = Instances[iid];
    float2 c = float2(vid & 1, vid >> 1); // triangle strip: (0,0) (1,0) (0,1) (1,1)
    float2 px = it.Rect.xy + c * it.Rect.zw - Origin;
    float2 ndc = px / Viewport * float2(2.0, -2.0) + float2(-1.0, 1.0);
    VSOut o;
    o.Pos = float4(ndc, 0.0, 1.0);
    o.Uv = c;
    o.Id = iid;
    return o;
}

uint Pcg(uint v)
{
    uint state = v * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}

float Hash1(uint v) { return Pcg(v) * (1.0 / 4294967295.0); }

float Hash2(float2 cell, float seed)
{
    int2 ci = int2(floor(cell)) + int2(65536, 65536);
    return Hash1(Pcg(uint(ci.x)) ^ (uint(ci.y) * 9277u) ^ (uint(seed) * 26699u));
}

float EdgeDistance(float2 lp, float2 size)
{
    float2 d = min(lp, size - lp);
    return min(d.x, d.y);
}

float4 PSMain(VSOut i) : SV_Target
{
    Instance it = Instances[i.Id];
    int mode = (int)(it.P2.x + 0.5);
    float seed = it.P2.y;
    float additive = it.P2.z;
    float t = it.P2.w;
    float2 size = max(it.Rect.zw, float2(1.0, 1.0));
    float2 lp = i.Uv * size;
    float3 col = it.Color.rgb;
    float a = 1.0;

    [branch] switch (mode)
    {
    case 0: // Solid with optional feather (P.x px)
    {
        float f = it.P.x;
        a = f > 0.0 ? saturate(EdgeDistance(lp, size) / f) : 1.0;
        break;
    }
    case 1: // NoiseBlocks: P = (cell px, density, flicker Hz, secondary mix)
    {
        float2 cell = floor(lp / it.P.x);
        float frame = floor(t * it.P.z);
        float h = Hash2(cell, seed + frame * 13.0);
        a = step(1.0 - it.P.y, h) * (0.55 + 0.45 * Hash2(cell + 17.0, seed + frame));
        float mixSel = step(Hash2(cell + 71.0, seed + frame * 7.0), it.P.w);
        col = lerp(it.Color.rgb, it.Color2.rgb, mixSel);
        // Soften the outer border so blocks do not look like hard rectangles.
        a *= saturate(EdgeDistance(lp, size) / max(it.P.x, 1.0));
        break;
    }
    case 2: // Scanlines: P = (spacing px, thickness px, scroll px/s)
    {
        float y = lp.y + t * it.P.z;
        float m = fmod(y, it.P.x);
        a = saturate(it.P.y - m + 0.5);
        float lineIndex = floor(y / it.P.x);
        a *= 0.65 + 0.35 * Hash1(uint(lineIndex + 100000.0) ^ uint(seed));
        break;
    }
    case 3: // SoftBand: P = (centre 0..1, half width 0..1, axis (0 = y, 1 = x), noise)
    {
        float coord = it.P.z > 0.5 ? i.Uv.x : i.Uv.y;
        float d = (coord - it.P.x) / it.P.y;
        float g = exp(-d * d * 3.0);
        float n = Hash2(floor(lp / 4.0), seed + floor(t * 10.0));
        a = g * (1.0 - it.P.w * n);
        col = lerp(it.Color2.rgb, it.Color.rgb, saturate(g * 1.3));
        break;
    }
    case 4: // Ring centred in rect: P = (radius px, thickness px, noise)
    {
        float r = length(lp - size * 0.5);
        float d = (r - it.P.x) / it.P.y;
        float g = exp(-d * d * 2.5);
        float n = Hash2(floor(lp / 4.0), seed + floor(t * 10.0));
        a = g * (1.0 - it.P.z * n);
        col = lerp(it.Color2.rgb, it.Color.rgb, saturate(g * 1.3));
        break;
    }
    case 5: // Grid: P = (cell px, line px, dropout 0..1, flicker Hz)
    {
        float2 g = lp / it.P.x;
        float2 f = frac(g) * it.P.x;
        float frame = floor(t * it.P.w);
        float2 cell = floor(g);
        float av = step(f.x, it.P.y) * step(it.P.z, Hash2(cell, seed + 1.0 + frame));
        float ah = step(f.y, it.P.y) * step(it.P.z, Hash2(cell + 997.0, seed + 2.0 + frame));
        a = max(av, ah);
        float edge = saturate(EdgeDistance(lp, size) / (0.12 * min(size.x, size.y)));
        a *= edge;
        // Brighter intersections.
        a = max(a, step(f.x, it.P.y * 2.5) * step(f.y, it.P.y * 2.5) * edge);
        break;
    }
    case 6: // EdgeNoise: P = (edge px, cell px, density, flicker Hz)
    {
        float d = EdgeDistance(lp, size);
        float e = saturate(1.0 - d / it.P.x);
        e *= e;
        float2 cell = floor(lp / it.P.y);
        float frame = floor(t * it.P.w);
        float h = Hash2(cell, seed + frame * 3.0);
        float lit = step(1.0 - it.P.z * e, h);
        a = e * (0.25 + 0.75 * lit);
        col = lerp(it.Color.rgb, it.Color2.rgb, step(0.85, Hash2(cell + 33.0, seed + frame)));
        break;
    }
    case 7: // Frame: P = (thickness px, dash px (0 = solid), dropout, flicker Hz)
    {
        float2 d2 = min(lp, size - lp);
        float d = min(d2.x, d2.y);
        a = step(d, it.P.x);
        if (it.P.y > 0.0)
        {
            bool horizontal = d2.y < d2.x;
            float along = horizontal ? lp.x : lp.y;
            float side = horizontal ? (lp.y < size.y * 0.5 ? 0.0 : 1.0) : (lp.x < size.x * 0.5 ? 2.0 : 3.0);
            float frame = floor(t * it.P.w);
            float dash = floor(along / it.P.y);
            a *= step(it.P.z, Hash2(float2(dash, side), seed + frame));
        }
        break;
    }
    case 8: // CodecBlocks: P = (cell px, density, flicker Hz, smear 0..1)
    {
        // Imitates broken block-based video decoding: each macroblock shows a quantised DCT-like basis
        // pattern, a flat mis-predicted colour, or a horizontally smeared streak.
        float2 cell = floor(lp / it.P.x);
        float frame = floor(t * it.P.z);
        float lit = step(1.0 - it.P.y, Hash2(cell, seed + frame * 5.0));
        float kind = Hash2(cell + 41.0, seed + frame * 3.0);
        float2 f = frac(lp / it.P.x);
        float v;
        if (kind < it.P.w)
        {
            // Smear: value constant along x within the row band, varying per sub-row.
            float row = floor(f.y * 4.0);
            v = Hash2(float2(cell.y * 4.0 + row, 3.0), seed + frame);
        }
        else if (kind < it.P.w + (1.0 - it.P.w) * 0.55)
        {
            float u = 1.0 + floor(Hash2(cell + 7.0, seed + frame) * 4.0);
            float w = floor(Hash2(cell + 13.0, seed + frame) * 4.0);
            v = 0.5 + 0.5 * cos(3.14159 * u * f.x) * cos(3.14159 * w * f.y);
            v = floor(v * 4.0) / 3.0; // coarse quantisation
        }
        else
        {
            v = Hash2(cell + 29.0, seed + frame);
        }
        float pick = Hash2(cell + 53.0, seed + frame * 11.0);
        float3 dark = it.Color.rgb * 0.08;
        col = pick < 0.45 ? lerp(dark, it.Color.rgb, v) : (pick < 0.8 ? lerp(dark, it.Color2.rgb, v) : lerp(it.Color.rgb, it.Color2.rgb, v));
        a = lit * (0.55 + 0.45 * v);
        break;
    }
    case 9: // Glyph 5x7 bitmap: P = (bits rows 0-3, bits rows 4-6, scanline dim 0..1, unused)
    {
        uint gx = (uint)min(floor(i.Uv.x * 5.0), 4.0);
        uint gy = (uint)min(floor(i.Uv.y * 7.0), 6.0);
        uint bitsA = (uint)(it.P.x + 0.5);
        uint bitsB = (uint)(it.P.y + 0.5);
        uint bit = gy < 4u ? (bitsA >> (gy * 5u + gx)) & 1u : (bitsB >> ((gy - 4u) * 5u + gx)) & 1u;
        float scan = 1.0 - it.P.z * step(0.5, frac(lp.y * 0.5));
        a = (float)bit * scan;
        break;
    }
    }

    float alpha = saturate(a * it.Color.a * GlobalAlpha);
    return float4(col * alpha, alpha * (1.0 - saturate(additive)));
}
