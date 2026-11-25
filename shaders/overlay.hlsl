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
    // ---- Frame source (Core/Rendering/FrameSourceMath.cs is the reference for these formulas)
    float  SourceKind;       // live capture bound at t1: 0 none, 1 picked window/display (fitted), 2 captured display
    float  SourceFit;        // picture: 0 fit, 1 fill, 2 stretch
    float  PictureAspect;    // custom image width / height
    float  SourceOpacity;    // picture opacity multiplier
    float4 SourceCrop;       // picture crop, or the fixed screen region (normalised)
    float  SourceScale;      // picture zoom inside each copy
    float  SourceBackground; // picture: 0 transparent bands, 1 black bands
    float  HistoryHead;      // newest history slice
    float  HistoryCount;     // valid history slices (1..4)
    float  HistoryIntervalMs;// time between history slices
    float  LiveRegion;       // screen: 0 = under the effect (Color2 / Rect), 1 = fixed region (SourceCrop)
    float  PictureReady;     // 1 when the custom image is bound at t2
    float  LiveAspect;       // picked capture source width / height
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
// Frame sources. Both may be bound at once, because effects can override the global source individually.
Texture2DArray<float4> SourceTex : register(t1);   // live capture history slices (bound when SourceKind > 0)
Texture2DArray<float4> PictureTex : register(t2);  // custom image, one slice (bound when PictureReady > 0)
SamplerState SourceSampler : register(s0);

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

// The procedural frame source: a generated skyline (clearly synthetic; used when the frame source is Procedural). The same UV, seed and
// sample time always identify the same source pixel, independent of placement.
float3 SyntheticFrame(float2 uv, float seed, float t, float detail)
{
    float x = uv.x + frac(seed * 0.013) + 0.014 * sin(t);
    float3 sky = lerp(float3(0.09, 0.14, 0.29), float3(0.85, 0.39, 0.34), saturate(uv.y * 1.5));
    float sun = length((uv - float2(0.68, 0.31)) * float2(1.6, 1));
    sky += float3(0.46, 0.38, 0.19) * (1 - smoothstep(0.12, 0.13, sun));
    [unroll] for (int layer = 0; layer < 2; layer++)
    {
        float column = x * (23 - layer * 12);
        float id = floor(column);
        float top = 0.32 + layer * 0.11 + 0.37 * Hash2(float2(id, layer), seed);
        float mask = smoothstep(top, top + 0.005, uv.y);
        float2 pane = frac(float2(column * 5, uv.y * 43));
        float lit = step(0.52, Hash2(floor(float2(column * 5, uv.y * 43)), seed));
        float glass = smoothstep(0.16, 0.34, pane.x) * (1 - smoothstep(0.45, 0.7, pane.y));
        float3 tower = lerp(float3(0.19, 0.23, 0.37), float3(0.04, 0.10, 0.16), layer);
        sky = lerp(sky, tower + detail * lit * glass * float3(0.34, 0.65, 0.63), mask);
    }
    return saturate(sky);
}

// Alpha contributed by the frame source for the current sample (pictures with transparency, Fit bands).
static float g_srcAlpha = 1.0;
// Picture fit/zoom as a per-axis scale around the centre, computed once per pixel in ShadeRegion (it depends only
// on the copy's aspect and the constants), so the many inlined FrameSource calls stay small and compile quickly.
static float2 g_pictureScale = float2(1, 1);
// The source this quad samples (0 procedural, 1 custom image, 2 live), resolved once per pixel in ShadeRegion.
static int g_src = 0;

// P.w carries the effect's source (2 procedural, 3 custom image, 4 live screen; below 1.5 = whatever is bound,
// live first). A source that is not bound (no consent, no image, capture failed) falls back to procedural imagery;
// the app's frame-source status says why.
int SourceOf(Instance it)
{
    float w = it.P.w;
    if (w > 3.5) return SourceKind > 0.5 ? 2 : 0;
    if (w > 2.5) return PictureReady > 0.5 ? 1 : 0;
    if (w > 1.5) return 0;
    return SourceKind > 0.5 ? 2 : (PictureReady > 0.5 ? 1 : 0);
}

float2 PictureScale(float2 size, float aspect)
{
    float cropAspect = aspect * SourceCrop.z / max(SourceCrop.w, 1e-4);
    float ratio = (size.x / max(size.y, 1e-4)) / max(cropAspect, 1e-4);
    float2 k = float2(1, 1);
    if (SourceFit < 0.5)      k = ratio > 1 ? float2(ratio, 1) : float2(1, 1 / ratio); // fit: whole picture visible
    else if (SourceFit < 1.5) k = ratio > 1 ? float2(1, 1 / ratio) : float2(ratio, 1); // fill: no empty bands
    return k / max(SourceScale, 0.01);
}

// The frame source for frame-based effects. uv runs 0..1 across the copy; lagMs selects older capture history.
// Never samples the overlay itself: overlay windows are excluded from capture (or live capture is refused).
// Mirrors Core/Rendering/FrameSourceMath.cs.
float3 FrameSource(Instance it, float2 uv, float2 size, float seed, float t, float detail, float lagMs)
{
    [branch] if (g_src == 0) return SyntheticFrame(uv, seed, t, detail);
    float2 tuv;
    float inside = 1;
    [branch] if (g_src == 2 && SourceKind > 1.5)
    {
        float4 src = it.Color2.z > 0.0 ? it.Color2 : it.Rect;
        tuv = LiveRegion > 0.5 ? SourceCrop.xy + saturate(uv) * SourceCrop.zw : saturate((src.xy + uv * src.zw - Origin) / Viewport);
    }
    else
    {
        float2 q = (uv - 0.5) * g_pictureScale + 0.5;
        inside = all(q >= 0.0) && all(q <= 1.0) ? 1 : 0;
        tuv = SourceCrop.xy + saturate(q) * SourceCrop.zw;
    }
    if (inside < 0.5)
    {
        // Outside a Fit picture (or picked window): transparent or black band. Alpha is the min across taps.
        g_srcAlpha = min(g_srcAlpha, SourceBackground > 0.5 ? SourceOpacity : 0);
        return float3(0, 0, 0);
    }
    [branch] if (g_src == 2)
    {
        float back = clamp(round(lagMs / max(HistoryIntervalMs, 1.0)), 0, max(HistoryCount - 1, 0));
        float slice = fmod(HistoryHead - back + HistoryCount * 4.0, max(HistoryCount, 1.0));
        return SourceTex.SampleLevel(SourceSampler, float3(tuv, slice), 0).rgb;
    }
    float4 c = PictureTex.SampleLevel(SourceSampler, float3(tuv, 0), 0);
    g_srcAlpha = min(g_srcAlpha, c.a * SourceOpacity); // picture transparency is kept
    return c.a > 1e-4 ? c.rgb : float3(0, 0, 0);
}

// Pattern for one sample position. Returns straight colour + coverage alpha.
float4 ShadeRegion(Instance it, int mode, float2 lp, float2 size)
{
    g_srcAlpha = 1.0;
    g_src = SourceOf(it);
    g_pictureScale = PictureScale(size, g_src == 2 ? LiveAspect : PictureAspect);
    float seed = it.P2.y;
    float t = it.P2.w;
    float2 uv = lp / size;
    float3 col = it.Color.rgb;
    float a = 1.0;

    [branch] switch (mode)
    {
    case 14: // Recursive Window Echo
    {
        float2 p = uv;
        float lag = 0;
        [unroll] for (int k = 0; k < 5; k++)
        {
            float2 inset = (p - float2(0.32, 0.18)) / 0.61;
            if (any(inset < 0) || any(inset > 1)) break;
            lag += 0.12;
            p = inset;
        }
        col = FrameSource(it, p, size, seed, t - lag, it.P.y, (lag / 0.12) * HistoryIntervalMs);
        if (g_src == 0 && p.y < 0.075) col = lerp(float3(0.08,0.18,0.22), float3(0.48,0.93,0.85), step(p.x,0.09));
        break;
    }
    case 15: // Vertical Slice Conveyor
    {
        float columns = floor(9 + 18 * it.P.y);
        float column = floor(uv.x * columns);
        float offset = sin(t * (1 + Hash2(float2(column,0),seed)) + column * 1.7) * 0.38 * it.P.x;
        float2 p = uv + float2(0, offset);
        a = smoothstep(0,0.025,min(p.y,1-p.y));
        col = FrameSource(it, saturate(p), size, seed, t, it.P.y, 0);
        break;
    }
    case 16: // Ghost Cascade
    {
        col = float3(0.30,0.88,0.94);
        a = 0;
        [unroll] for (int k = 0; k < 5; k++)
        {
            float2 p = (uv - k * float2(0.101,0.064)) / float2(0.58,0.68);
            float ridge = 0.38 + 0.23 * Hash2(float2(floor(p.x*18 + sin(t-k*0.13)),0),seed);
            float cut = Hash2(floor(p * float2(41,26)),seed + k);
            if (all(p >= 0) && all(p <= 1) && cut > k*0.135)
                a = max(a, exp(-abs(p.y-ridge)*23) * (1-k*0.13));
        }
        break;
    }
    case 17: // Retinal Scan Failure
    {
        float2 d = (uv-0.5)*float2(size.x/size.y,1);
        float radius = length(d);
        float angle = atan2(d.y,d.x);
        float scan = frac(t*0.78 + 0.035*sin(floor(t*7)));
        float ticks = step(0.58,frac(angle*10.2));
        float rim = exp(-abs(radius - 0.31 - 0.014*sin(angle*3+t*4))*200);
        float beam = exp(-abs(uv.y-scan)*60) * smoothstep(0.39,0.34,radius);
        float ruler = ticks * step(0.36,radius)*step(radius,0.38);
        float2 tag = (uv-float2(0.56,0.19))*float2(44,92);
        float marks = all(tag >= 0) && all(tag < float2(7,3)) ?
            step(0.35, Hash2(floor(tag), seed + floor(t*3))) * step(frac(tag.x),0.77) : 0;
        a = saturate(rim+beam+ruler+marks);
        col = lerp(float3(0.23,0.95,0.77),float3(1,0.44,0.29),beam);
        break;
    }
    case 18: // Signal Inversion
    {
        float band = sin(uv.y*16+t*4 + 0.6*sin(uv.x*5));
        float zone = smoothstep(-0.35,0.35,band);
        float3 source = FrameSource(it, uv+float2(0.04*zone*it.P.x,0), size, seed, t, it.P.y, 0);
        col = lerp(source,1-source.brg,zone);
        a = 0.25+0.7*zone;
        break;
    }
    case 19: // Data Rain Burst
    {
        float2 grid = float2(24+floor(it.P.y*19),24);
        float column = floor(uv.x * grid.x);
        float speed = 0.55 + Hash2(float2(column,0),seed);
        float2 p = uv*grid - float2(0,t*11*speed);
        float packet = frac(uv.y*0.85 - t*speed + Hash2(float2(column,1),seed));
        float2 bit = floor(frac(p)*float2(5,7));
        float bits = Hash2(bit + floor(p)*13,seed);
        a = smoothstep(0.51,0.62,bits)*step(frac(p.x),0.86)*smoothstep(0.47,0.96,packet);
        col = lerp(float3(0.21,0.51,0.99),float3(1,0.69,0.28),step(0.92,packet));
        break;
    }
    case 20: // Neural Pulse Rupture
    {
        float2 d = (uv-it.P.zw)*float2(size.x/size.y,1);
        float angle = atan2(d.y,d.x);
        float wave = frac(t*0.9);
        float r = length(d)+0.036*sin(7*angle+t)+0.023*cos(11*angle);
        float delta = abs(r-wave*0.68);
        float ticks = step(0.73,frac(angle*13+wave));
        a = saturate(exp(-delta*88) + ticks*exp(-abs(delta-0.05)*42));
        col = lerp(float3(0.99,0.24,0.39),float3(0.95,0.74,0.32),ticks);
        break;
    }
    case 21: // Edge Leakage
    {
        if (it.P.z >= 3) uv = uv.yx;
        if (it.P.z == 2 || it.P.z == 4) uv.x = 1 - uv.x;
        float row = floor(uv.y*(28+20*it.P.y));
        float lengthX = 0.17 + 0.8*Hash2(float2(row,0),seed)*(.72+.28*sin(t*3+row));
        float tail = saturate(1-abs(uv.x-0.25)/lengthX);
        float gap = Hash2(float2(floor(uv.x*29),row),seed);
        a = tail*step(0.22,gap)*step(0.37,frac(uv.y*(28+20*it.P.y)));
        col = FrameSource(it, float2(0.65+uv.x*0.18,uv.y), size, seed, t, it.P.y, 0) + float3(0.05,0.26,0.32)*tail;
        break;
    }
    case 22: // Tearing Rift
    {
        float seam = 0.12+0.72*uv.x+0.052*sin(uv.x*27+t)+0.024*sin(uv.x*79-t*2);
        float aperture = 0.13*sin(uv.x*3.14159)*(.35+.65*abs(sin(t*2)))*it.P.x;
        float dist = abs(uv.y-seam);
        float lip = exp(-abs(dist-aperture)*230);
        float splitLip = exp(-abs(uv.y-seam+0.09*sin(uv.x*9))*160)*step(0.52,uv.x);
        col = lerp(FrameSource(it, frac(uv+float2(0.27,0.35)), size, seed, t, it.P.y, 0),float3(1,0.46,0.31),lip);
        a = saturate(smoothstep(aperture+0.003,aperture,dist)+lip+splitLip);
        break;
    }
    case 23: // Time Skip
    {
        float row = floor(uv.y*9);
        float clock = t*3+row*0.23;
        float hold = floor(clock)/3;
        float slip = (frac(clock)-0.5)*step(0.43,Hash2(float2(row,floor(t*3)),seed));
        col = FrameSource(it, frac(uv+float2(slip*0.38*it.P.x,0)), size, seed, hold, it.P.y, 0);
        a = 0.4+abs(slip);
        break;
    }
    case 24: // Phantom Focus
    {
        float2 d = (uv-0.5)*float2(size.x/size.y,1);
        float r = length(d);
        float shift = (0.004+0.018*abs(sin(t*2.1)))*it.P.x;
        float3 focus = FrameSource(it, uv, size, seed, t, it.P.y, 0)*0.2;
        [loop] for (int k=0; k<4; k++)
        {
            float2 dp = float2(cos(k*1.5708),sin(k*1.5708))*shift;
            focus += FrameSource(it, uv+dp, size, seed, t, it.P.y, 0)*0.2;
        }
        focus.r = lerp(focus.r,FrameSource(it, uv+float2(shift,0), size, seed, t, it.P.y, 0).r,0.5);
        float bracket = exp(-abs(max(abs(d.x),abs(d.y))-0.25-shift)*220)*step(0.17,min(abs(d.x),abs(d.y)));
        col = lerp(focus,float3(0.41,1,0.78),bracket);
        a = smoothstep(0.48,0.34,r);
        break;
    }
    case 13:
    {
        float2 shift = float2(it.P.x / size.x, 0);
        col = FrameSource(it, uv, size, seed, t, it.P.y, it.P.z);
        if (it.P.x > 0.01)
        {
            col.r = FrameSource(it, uv + shift, size, seed, t, it.P.y, it.P.z).r;
            col.b = FrameSource(it, uv - shift, size, seed, t, it.P.y, it.P.z).b;
        }
        break;
    }
    }
    return float4(col, a * saturate(g_srcAlpha));
}

float4 Shade(Instance it, int mode, float2 lp, float2 size)
{
    float seed = it.P2.y;
    float t = it.P2.w;
    float2 uv = lp / size;
    float3 col = it.Color.rgb;
    float a = 1;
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
    case 10: // Slices: P = (row px, density 0..1, max shift px, flicker Hz). Colour = channel A, Color2 = channel B.
    {
        // A field of thin horizontal data slices, each displaced sideways by its own amount, split into a
        // channel-A copy (+c) and a channel-B copy (-c) with a bright core where they overlap, and a fine
        // per-column data texture. Everything is evaluated per device pixel, so it stays sharp at any size.
        float rowH = max(it.P.x, 1.0);
        float frame = floor(t * it.P.w);
        float row = floor(lp.y / rowH);
        float lit = step(1.0 - it.P.y, Hash2(float2(row, 0.0), seed + frame * 7.0));
        float sh = (Hash2(float2(row, 1.0), seed + frame * 3.0) * 2.0 - 1.0) * it.P.z;
        float x0 = Hash2(float2(row, 2.0), seed + frame) * size.x * 0.55;
        float len = size.x * (0.2 + 0.8 * Hash2(float2(row, 3.0), seed + frame * 5.0));
        float xs = lp.x - sh;
        float c = max(1.0, abs(sh) * 0.18 + 1.0);
        float sa = step(x0, xs - c) * step(xs - c, x0 + len);
        float sb = step(x0, xs + c) * step(xs + c, x0 + len);
        float colCell = floor(xs / max(2.0, rowH * 0.8));
        float tex = 0.35 + 0.65 * Hash2(float2(colCell, row), seed + frame * 11.0);
        float fy = frac(lp.y / rowH);
        float body = smoothstep(0.0, 0.18, fy) * smoothstep(1.0, 0.82, fy); // soft top/bottom inside the row
        float both = sa * sb;
        col = both > 0.5 ? lerp(float3(0.92, 0.97, 1.0), lerp(it.Color.rgb, it.Color2.rgb, 0.5), 0.35)
                         : (sa > 0.5 ? it.Color.rgb : it.Color2.rgb);
        a = lit * max(sa, sb) * tex * lerp(0.6, 1.0, body) * (both > 0.5 ? 1.0 : 0.8);
        break;
    }
    case 11: // Shards (Voronoi fracture): P = (cell px, crack px, reveal 0..1.2, fill 0..1). Colour = crack, Color2 = fill.
    {
        float2 g = lp / max(it.P.x, 4.0);
        float2 gi = floor(g);
        float2 gf = frac(g);
        float f1 = 8.0, f2 = 8.0;
        float2 best = 0;
        [unroll] for (int yy = -1; yy <= 1; yy++)
        [unroll] for (int xx = -1; xx <= 1; xx++)
        {
            float2 o = float2(xx, yy);
            float2 pnt = float2(Hash2(gi + o, seed), Hash2(gi + o + 31.0, seed));
            float d = length(o + pnt - gf);
            if (d < f1) { f2 = f1; f1 = d; best = gi + o; }
            else if (d < f2) { f2 = d; }
        }
        // Distance to the cell border in logical px (F2 - F1 approximation), anti-aliased at one device pixel.
        float edgePx = (f2 - f1) * 0.5 * it.P.x;
        float aaPx = 1.0 / max(PixelScale, 0.25);
        float halfW = max(it.P.y * 0.5, aaPx * 0.5);
        float crack = 1.0 - smoothstep(halfW, halfW + aaPx, edgePx);
        float coreLine = 1.0 - smoothstep(halfW * 0.35, halfW * 0.35 + aaPx, edgePx);
        // Reveal grows from the rect centre, cell by cell (jagged front).
        float cellH = Hash2(best, seed + 5.0);
        // Elliptical distance (1 at the edge midpoints, ~1.41 in the corners): reveals <= 1 stay organic,
        // larger values fill the whole rect. The front is soft over ~0.1 so it never ends in a hard line.
        float rd = length((lp - size * 0.5) / max(size * 0.5, 1.0)) + (cellH - 0.5) * 0.18;
        float vis = smoothstep(it.P.z, it.P.z - 0.1, rd);
        float fillA = it.P.w * step(0.35, cellH) * (0.25 + 0.75 * Hash2(best, seed + 9.0));
        col = lerp(it.Color2.rgb * (0.55 + 0.45 * cellH), it.Color.rgb, crack);
        col = lerp(col, float3(0.95, 0.98, 1.0), coreLine * 0.6);
        a = vis * max(crack, fillA);
        break;
    }
    case 12: // Streak: P = (direction 0 +x / 1 -x / 2 +y / 3 -y, head 0..1, chroma px, breakup 0..1)
    {
        // Motion streak along an axis: a long faint tail building up to a bright head, then a short
        // falloff. Channel A leads, channel B trails, soft profile across the axis.
        int dir = (int)(it.P.x + 0.5);
        bool alongX = dir < 2;
        float alongSize = alongX ? size.x : size.y;
        float u = alongX ? uv.x : uv.y;
        if (dir == 1 || dir == 3) u = 1.0 - u;
        float v = alongX ? uv.y : uv.x;
        float head = clamp(it.P.y, 0.02, 1.0);
        float cu = it.P.z / max(alongSize, 1.0);
        float ua = u - cu, ub = u + cu;
        float ta = ua <= head ? pow(saturate(ua / head), 2.2) : exp(-(ua - head) * 60.0);
        float tb = ub <= head ? pow(saturate(ub / head), 2.2) : exp(-(ub - head) * 60.0);
        float tw = u <= head ? pow(saturate(u / head), 3.0) : exp(-(u - head) * 90.0);
        float across = (v - 0.5) * 2.0;
        float prof = exp(-across * across * 2.2);
        float2 bp = alongX ? float2(lp.x / 3.0, lp.y / 1.5) : float2(lp.y / 3.0, lp.x / 1.5);
        float breakup = 1.0 - it.P.w * Hash2(floor(bp), seed + floor(t * 24.0));
        float3 c3 = it.Color.rgb * ta + it.Color2.rgb * tb + float3(0.95, 0.98, 1.0) * tw * 0.7;
        a = saturate(max(max(ta, tb), tw)) * prof * breakup;
        col = c3 / max(max(c3.r, max(c3.g, c3.b)), 1e-3);
        break;
    }
    }
    return float4(col, a);
}

bool Supersampled(int mode)
{
    return mode == 1 || mode == 5 || mode == 7 || mode == 8 || mode == 9 || mode == 10;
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
    else if (mode >= 13)
    {
        float4 region = ShadeRegion(it, mode, lp, size);
        col = region.rgb;
        a = region.a;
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
