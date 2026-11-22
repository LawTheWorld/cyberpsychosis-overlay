// CYBERPSYCHOSIS overlay shader.
// Every element is an instanced quad read from a structured buffer. The pixel shader picks a
// procedural pattern by mode. Output is premultiplied alpha; "additive" (P2.z) lowers the written
// alpha so the colour adds light instead of covering (premultiplied-additive trick).
// Keep mode numbers in sync with Cyberpsychosis.Core.Rendering.ShaderMode.
//
// Fidelity model (driven by the graphics quality system, see Core/Rendering/RenderQuality.cs):
//  * Every quad is expanded by one device pixel and its edges get analytic coverage, so geometry at
//    sub-pixel positions is anti-aliased instead of popping between pixels. Pixel-aligned geometry
//    stays perfectly crisp.
//  * Hard-edged digital patterns (noise blocks, grid, frames, codec blocks, glyphs) are supersampled
//    with AaSamples taps (1, 4 or 8). Their blockiness is deliberate; supersampling only removes the
//    accidental stair-stepping when cells do not land on whole pixels.
//  * Smooth modes (bands, rings) use grain whose size follows Grain (0 = coarse 4 px cells, 1 = fine
//    interpolated grain), and Dither adds +-0.5 LSB noise to stop 8-bit banding in soft gradients.

cbuffer Frame : register(b0)
{
    float2 Origin;      // top-left of this display in virtual-desktop pixels
    float2 Viewport;    // logical size of this display in pixels
    float  GlobalTime;
    float  GlobalAlpha; // master fade (used for safe shutdown fades)
    float  PixelScale;  // device pixels per logical pixel (render scale)
    float  AaSamples;   // 1, 4 or 8 supersampling taps for hard-edged modes
    float  Grain;       // 0..1 noise/grain fidelity
    float  Dither;      // 0 or 1
    float  EdgeAa;      // 0 or 1: analytic edge coverage on every quad
    float  FrameIndex;  // changes every frame (temporal dither)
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
    float2 Lp  : TEXCOORD0; // position relative to the rect's top-left in logical px (outside 0..size in the AA pad)
    nointerpolation uint Id : TEXCOORD1;
};

VSOut VSMain(uint vid : SV_VertexID, uint iid : SV_InstanceID)
{
    Instance it = Instances[iid];
    float2 c = float2(vid & 1, vid >> 1); // triangle strip: (0,0) (1,0) (0,1) (1,1)
    float pad = EdgeAa > 0.5 ? 1.0 / max(PixelScale, 0.25) : 0.0; // one device pixel
    float2 lp = lerp(-pad.xx, it.Rect.zw + pad, c);
    float2 px = it.Rect.xy + lp - Origin;
    float2 ndc = px / Viewport * float2(2.0, -2.0) + float2(-1.0, 1.0);
    VSOut o;
    o.Pos = float4(ndc, 0.0, 1.0);
    o.Lp = lp;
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

// Bilinear value noise with smoothstep weights: no visible cell squares.
float ValueNoise(float2 p, float seed)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = Hash2(i, seed);
    float b = Hash2(i + float2(1, 0), seed);
    float c = Hash2(i + float2(0, 1), seed);
    float d = Hash2(i + float2(1, 1), seed);
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// Grain for smooth modes. Grain 0 reproduces the original coarse 4 px hash cells; higher values shrink
// the cells towards one device pixel and blend in interpolated noise so it reads as fine signal grain.
float GrainNoise(float2 lp, float seed, float t)
{
    float frame = floor(t * 10.0);
    float cellPx = lerp(4.0, 1.0, Grain);               // device pixels
    float cell = cellPx / max(PixelScale, 0.25);        // logical px
    float coarse = Hash2(floor(lp / cell), seed + frame);
    float smoothN = ValueNoise(lp / (cell * 2.5), seed + frame * 3.0);
    return lerp(coarse, 0.35 * coarse + 0.65 * smoothN, saturate(Grain * 1.4));
}

float EdgeDistance(float2 lp, float2 size)
{
    float2 d = min(lp, size - lp);
    return min(d.x, d.y);
}

uint GlyphBit(float2 uv, float4 P)
{
    if (any(uv < 0.0) || any(uv >= 1.0)) return 0u;
    uint gx = (uint)min(floor(uv.x * 5.0), 4.0);
    uint gy = (uint)min(floor(uv.y * 7.0), 6.0);
    uint bitsA = (uint)(P.x + 0.5);
    uint bitsB = (uint)(P.y + 0.5);
    return gy < 4u ? (bitsA >> (gy * 5u + gx)) & 1u : (bitsB >> ((gy - 4u) * 5u + gx)) & 1u;
}

// Pattern for one sample position. Returns straight colour + coverage alpha.
float4 Shade(Instance it, int mode, float2 lp, float2 size)
{
    float seed = it.P2.y;
    float t = it.P2.w;
    float2 uv = lp / size;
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
    case 2: // Scanlines: P = (spacing px, thickness px, scroll px/s) — analytic AA line profile
    {
        float y = lp.y + t * it.P.z;
        float halfT = it.P.y * 0.5;
        float rel = (y - halfT) / it.P.x;
        float dm = abs(frac(rel + 0.5) - 0.5) * it.P.x; // distance to the nearest line centre
        a = saturate((halfT - dm) * PixelScale + 0.5);
        float lineIndex = floor(rel + 0.5);
        a *= 0.65 + 0.35 * Hash1(uint(lineIndex + 100000.0) ^ uint(seed));
        break;
    }
    case 3: // SoftBand: P = (centre 0..1, half width 0..1, axis (0 = y, 1 = x), noise)
    {
        float coord = it.P.z > 0.5 ? uv.x : uv.y;
        float d = (coord - it.P.x) / it.P.y;
        float g = exp(-d * d * 3.0);
        float n = GrainNoise(lp, seed, t);
        a = g * (1.0 - it.P.w * n);
        col = lerp(it.Color2.rgb, it.Color.rgb, saturate(g * 1.3));
        break;
    }
    case 4: // Ring centred in rect: P = (radius px, thickness px, noise)
    {
        float r = length(lp - size * 0.5);
        float d = (r - it.P.x) / it.P.y;
        float g = exp(-d * d * 2.5);
        float n = GrainNoise(lp, seed, t);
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
        // Cells shrink with grain fidelity (never below one device pixel).
        float cellSize = max(it.P.y * lerp(1.0, 0.45, Grain), 1.0 / max(PixelScale, 0.25));
        float2 cell = floor(lp / cellSize);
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
        uint bit = GlyphBit(uv, it.P);
        // Scanline dim follows the glyph's own rows (lower part of each bit row), not device pixels, so it
        // stays a clean CRT accent at any size instead of striping the strokes.
        float rowF = frac(uv.y * 7.0);
        float scan = 1.0 - it.P.z * smoothstep(0.62, 0.78, rowF);
        a = (float)bit * scan;
        break;
    }
    }
    return float4(col, a);
}

bool Supersampled(int mode)
{
    return mode == 1 || mode == 5 || mode == 7 || mode == 8 || mode == 9;
}

static const float2 Rgss4[4] = { float2(0.125, 0.375), float2(0.375, -0.125), float2(-0.125, -0.375), float2(-0.375, 0.125) };
static const float2 Msaa8[8] = { float2(1, -3), float2(-1, 3), float2(5, 1), float2(-3, -5),
                                 float2(-5, 5), float2(-7, -1), float2(3, 7), float2(7, -7) };

float4 PSMain(VSOut i) : SV_Target
{
    Instance it = Instances[i.Id];
    int mode = (int)(it.P2.x + 0.5);
    float additive = it.P2.z;
    float2 size = max(it.Rect.zw, float2(1e-3, 1e-3));
    float2 lp = i.Lp;
    // Screen-space derivatives (uniform control flow): logical px per device pixel along x / y.
    float2 dx = ddx(lp);
    float2 dy = ddy(lp);

    // Analytic coverage of the quad itself (signed distance to the rect edge, in device pixels).
    float cover = 1.0;
    if (EdgeAa > 0.5)
    {
        float2 sd = min(lp, size - lp);
        cover = saturate(min(sd.x, sd.y) * PixelScale + 0.5);
    }

    float3 col;
    float a;
    int taps = (int)(AaSamples + 0.5);
    bool frameInterior = false;
    if (mode == 7)
    {
        // Frames are mostly empty inside: skip the pattern well away from the border.
        float2 d2 = min(lp, size - lp);
        frameInterior = min(d2.x, d2.y) > it.P.x + 2.0 / max(PixelScale, 0.25);
    }
    [branch] if (cover <= 0.0 || frameInterior)
    {
        col = 0;
        a = 0;
    }
    else if (Supersampled(mode) && taps > 1)
    {
        float4 acc = 0;
        [loop] for (int s = 0; s < taps; s++)
        {
            float2 o = taps >= 8 ? Msaa8[s] / 16.0 : Rgss4[s & 3];
            float4 r = Shade(it, mode, lp + dx * o.x + dy * o.y, size);
            acc += float4(r.rgb * r.a, r.a);
        }
        acc /= taps;
        a = acc.a;
        col = a > 1e-5 ? acc.rgb / a : it.Color.rgb;
    }
    else
    {
        float4 r = Shade(it, mode, lp, size);
        col = r.rgb;
        a = r.a;
    }

    float alpha = saturate(a * cover * it.Color.a * GlobalAlpha);
    float3 pm = col * alpha;
    if (Dither > 0.5 && alpha > 0.0)
    {
        // +-0.5 LSB triangular noise, varying per frame: removes banding in soft gradients.
        uint2 p = (uint2)i.Pos.xy;
        uint f = (uint)FrameIndex;
        float n = Hash1(p.x * 1973u ^ p.y * 9277u ^ f * 26699u) + Hash1(p.y * 3571u ^ p.x * 7919u ^ f * 104729u) - 1.0;
        pm = max(pm + n * (0.5 / 255.0), 0.0);
    }
    return float4(pm, alpha * (1.0 - saturate(additive)));
}
