using System.Numerics;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Rendering;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace Cyberpsychosis.Rendering;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct FrameConstants
{
    public Vector2 Origin;
    public Vector2 Viewport;
    public float GlobalTime;
    public float GlobalAlpha;
    public float PixelScale;
    public float AaSamples;
    public float Grain;
    public float Dither;
    public float EdgeAa;
    public float FrameIndex;
    // ---- Frame source (see overlay.hlsl FrameSource and Core FrameSourceMath)
    public float SourceKind;
    public float SourceFit;
    public float PictureAspect;
    public float SourceOpacity;
    public Vector4 SourceCrop;
    public float SourceScale;
    public float SourceBackground;
    public float HistoryHead;
    public float HistoryCount;
    public float HistoryIntervalMs;
    public float LiveRegion;
    public float PictureReady;
    public float LiveAspect;
    public const int SizeInBytes = 112;

    /// <summary>Copies a resolved frame-source binding into the constants.</summary>
    public void Apply(in FrameSourceConstants source)
    {
        SourceKind = (float)source.Live;
        PictureReady = source.PictureReady ? 1 : 0;
        LiveAspect = source.LiveAspect;
        SourceFit = (float)source.Fit;
        PictureAspect = source.PictureAspect;
        SourceOpacity = source.Opacity;
        SourceCrop = source.Crop;
        SourceScale = source.Scale;
        SourceBackground = source.BlackBackground ? 1 : 0;
        HistoryHead = source.HistoryHead;
        HistoryCount = Math.Max(1, source.HistoryCount);
        HistoryIntervalMs = source.HistoryIntervalMs;
        LiveRegion = source.FixedRegion ? 1 : 0;
    }

    /// <summary>Fills the fidelity fields from a resolved <see cref="RenderQuality"/>.</summary>
    public void Apply(RenderQuality q, float pixelScale, uint frameIndex)
    {
        PixelScale = pixelScale;
        AaSamples = q.AaSamples;
        Grain = q.Grain;
        Dither = q.Dither ? 1 : 0;
        EdgeAa = q.EdgeAa ? 1 : 0;
        FrameIndex = frameIndex % 65536;
    }
}

/// <summary>
/// Owns the Direct3D 11 device, the DirectComposition device, the shared shaders/states and the
/// dynamic instance buffer. One instance is shared by all overlay windows on the render thread.
/// </summary>
public sealed class GraphicsDevice : IDisposable
{
    private const string ShaderFile = "overlay.hlsl";

    /// <summary>
    /// Compiles the overlay shaders into the on-disk cache without creating a device (first launch takes a few
    /// seconds for the pixel shader). Safe to call on a background thread at app start; failures are only logged.
    /// </summary>
    public static void WarmShaderCache()
    {
        try
        {
            var source = ShaderSource.Load(ShaderFile);
            ShaderCompiler.Compile(source, "VSMain", "vs_5_0", ShaderFile);
            ShaderCompiler.Compile(source, "PSMain", "ps_5_0", ShaderFile);
        }
        catch (Exception ex) { Core.Diagnostics.Log.Warn($"Shader warm-up failed (will compile on first start): {ex.Message}"); }
    }

    private ID3D11Buffer? _instanceBuffer;
    private ID3D11ShaderResourceView? _instanceSrv;
    private int _instanceCapacity;

    private GraphicsDevice(ID3D11Device device, ID3D11DeviceContext context, bool isWarp)
    {
        Device = device;
        Context = context;
        IsWarp = isWarp;
        using (var dxgiDevice = device.QueryInterface<IDXGIDevice>())
        using (var adapter = dxgiDevice.GetAdapter())
        {
            AdapterName = adapter.Description.Description;
            Composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
        }
        Factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);

        var source = ShaderSource.Load(ShaderFile);
        var vsCode = ShaderCompiler.Compile(source, "VSMain", "vs_5_0", "overlay.hlsl");
        var psCode = ShaderCompiler.Compile(source, "PSMain", "ps_5_0", "overlay.hlsl");
        VertexShader = device.CreateVertexShader(vsCode.Span);
        PixelShader = device.CreatePixelShader(psCode.Span);

        // Premultiplied alpha blending.
        var blend = new BlendDescription(Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha);
        BlendState = device.CreateBlendState(blend);
        RasterizerState = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
        FrameBuffer = device.CreateBuffer(new BufferDescription(FrameConstants.SizeInBytes, BindFlags.ConstantBuffer,
            ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));
        // Linear filtering at native resolution: frame copies stay sharp (no mips, no blur by default).
        SourceSampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        EnsureInstanceCapacity(1024);
    }

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public IDXGIFactory2 Factory { get; }
    public IDCompositionDevice Composition { get; }
    public ID3D11VertexShader VertexShader { get; }
    public ID3D11PixelShader PixelShader { get; }
    public ID3D11BlendState BlendState { get; }
    public ID3D11RasterizerState RasterizerState { get; }
    public ID3D11Buffer FrameBuffer { get; }
    public ID3D11SamplerState SourceSampler { get; }
    public bool IsWarp { get; }
    public string AdapterName { get; }

    /// <summary>Creates a hardware device, falling back to WARP (software) if no suitable GPU is available.</summary>
    public static GraphicsDevice Create(bool allowWarpFallback = true)
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        var flags = DeviceCreationFlags.BgraSupport;
        var hr = D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware, flags, levels, out ID3D11Device? device, out ID3D11DeviceContext? context);
        if (hr.Success && device is not null && context is not null)
        {
            var gd = new GraphicsDevice(device, context, false);
            Log.Info($"Direct3D 11 hardware device created on '{gd.AdapterName}' (feature level {device.FeatureLevel}).");
            return gd;
        }
        Log.Warn($"Hardware Direct3D 11 device unavailable (0x{hr.Code:X8}).");
        if (!allowWarpFallback) throw new InvalidOperationException("No Direct3D 11 hardware device available.");
        hr = D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Warp, flags, levels, out device, out context);
        if (hr.Failure || device is null || context is null)
            throw new InvalidOperationException($"Could not create a Direct3D 11 device (0x{hr.Code:X8}).");
        Log.Warn("Using the WARP software rasterizer. Expect higher CPU usage; lower the FPS cap or render scale.");
        return new GraphicsDevice(device, context, true);
    }

    public static bool IsDeviceLost(Result r)
        => r.Code == unchecked((int)0x887A0005) /* DXGI_ERROR_DEVICE_REMOVED */
        || r.Code == unchecked((int)0x887A0007) /* DXGI_ERROR_DEVICE_RESET */
        || r.Code == unchecked((int)0x887A0020); /* DXGI_ERROR_DRIVER_INTERNAL_ERROR */

    public Result DeviceRemovedReason => Device.DeviceRemovedReason;

    private void EnsureInstanceCapacity(int count)
    {
        if (count <= _instanceCapacity && _instanceBuffer is not null) return;
        var cap = Math.Max(1024, _instanceCapacity);
        while (cap < count) cap *= 2;
        _instanceSrv?.Dispose();
        _instanceBuffer?.Dispose();
        _instanceBuffer = Device.CreateBuffer(new BufferDescription((uint)(cap * QuadInstance.SizeInBytes), BindFlags.ShaderResource,
            ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, QuadInstance.SizeInBytes));
        _instanceSrv = Device.CreateShaderResourceView(_instanceBuffer,
            new ShaderResourceViewDescription(_instanceBuffer, Format.Unknown, 0, (uint)cap, BufferExtendedShaderResourceViewFlags.None));
        _instanceCapacity = cap;
    }

    /// <summary>
    /// Draws the quads into <paramref name="rtv"/> (cleared to transparent first unless <paramref name="clear"/> is false,
    /// which composites them over what the target already holds, e.g. the Stream View's desktop copy). <paramref name="live"/> is the live
    /// capture history (t1), <paramref name="picture"/> the custom image (t2); a missing view forces its flag off, so
    /// effects asking for that source draw procedural imagery.
    /// </summary>
    public unsafe void Draw(ID3D11RenderTargetView rtv, int targetWidth, int targetHeight, ReadOnlySpan<QuadInstance> quads, in FrameConstants frame,
                            ID3D11ShaderResourceView? live = null, ID3D11ShaderResourceView? picture = null, bool clear = true)
    {
        var ctx = Context;
        if (clear) ctx.ClearRenderTargetView(rtv, new Vortice.Mathematics.Color4(0, 0, 0, 0));
        if (quads.Length == 0) return;

        EnsureInstanceCapacity(quads.Length);
        var mapped = ctx.Map(_instanceBuffer!, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        fixed (QuadInstance* src = quads)
            Buffer.MemoryCopy(src, (void*)mapped.DataPointer, (long)_instanceCapacity * QuadInstance.SizeInBytes, (long)quads.Length * QuadInstance.SizeInBytes);
        ctx.Unmap(_instanceBuffer!);

        var cb = ctx.Map(FrameBuffer, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        *(FrameConstants*)cb.DataPointer = frame;
        if (live is null) ((FrameConstants*)cb.DataPointer)->SourceKind = 0;      // nothing bound: procedural
        if (picture is null) ((FrameConstants*)cb.DataPointer)->PictureReady = 0;
        ctx.Unmap(FrameBuffer);

        ctx.OMSetRenderTargets(rtv, null);
        ctx.OMSetBlendState(BlendState);
        ctx.RSSetState(RasterizerState);
        ctx.RSSetViewport(new Vortice.Mathematics.Viewport(0, 0, targetWidth, targetHeight));
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        ctx.IASetInputLayout(null);
        ctx.VSSetShader(VertexShader);
        ctx.PSSetShader(PixelShader);
        ctx.VSSetConstantBuffer(0, FrameBuffer);
        ctx.PSSetConstantBuffer(0, FrameBuffer);
        ctx.VSSetShaderResource(0, _instanceSrv!);
        ctx.PSSetShaderResource(0, _instanceSrv!);
        ctx.PSSetShaderResource(1, live!);    // null unbinds a stale view
        ctx.PSSetShaderResource(2, picture!);
        ctx.PSSetSampler(0, SourceSampler);
        ctx.DrawInstanced(4, (uint)quads.Length, 0, 0);
    }

    public void Dispose()
    {
        try { Context.ClearState(); Context.Flush(); } catch (SharpGenException) { }
        _instanceSrv?.Dispose();
        _instanceBuffer?.Dispose();
        FrameBuffer.Dispose();
        SourceSampler.Dispose();
        RasterizerState.Dispose();
        BlendState.Dispose();
        PixelShader.Dispose();
        VertexShader.Dispose();
        Composition.Dispose();
        Factory.Dispose();
        Context.Dispose();
        Device.Dispose();
    }
}

