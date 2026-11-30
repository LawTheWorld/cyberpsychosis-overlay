using System.Numerics;
using Cyberpsychosis.Core.Rendering;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Cyberpsychosis.Rendering;

/// <summary>
/// An opaque flip-model swap chain for the Stream View window. The back buffer has the mirrored display's native
/// size; DXGI stretches it to the window's client area, so resizing the window never reallocates. Each frame the
/// newest display capture (which already filters our overlays and this window out) is copied in on the GPU, then
/// the same effect quads the overlay draws are composited on top.
/// </summary>
public sealed class WindowSurface : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly IDXGISwapChain1 _swapChain;
    private ID3D11Texture2D _back;
    private ID3D11RenderTargetView _rtv;

    public WindowSurface(GraphicsDevice gd, nint hwnd, int width, int height)
    {
        _gd = gd;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        var desc = new SwapChainDescription1
        {
            Width = (uint)Width,
            Height = (uint)Height,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore,
            Flags = SwapChainFlags.None,
        };
        _swapChain = gd.Factory.CreateSwapChainForHwnd(gd.Device, hwnd, desc, null, null);
        // No Alt+Enter or other DXGI window hooks: this is an ordinary window owned by another thread.
        try { gd.Factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll); } catch (SharpGenException) { }
        _back = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _rtv = gd.Device.CreateRenderTargetView(_back, null);
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Frames presented with a desktop copy underneath (diagnostics).</summary>
    public long DesktopFrames { get; private set; }
    public long Frames { get; private set; }

    /// <summary>
    /// Copies the desktop (or clears to black if <paramref name="desktop"/> has no frame), draws the quads over it in the
    /// display's coordinate space and presents without waiting for vsync.
    /// </summary>
    public Result RenderAndPresent(ScreenCapture? desktop, ReadOnlySpan<QuadInstance> quads, Vector2 origin, int logicalWidth, int logicalHeight,
                                   float time, RenderQuality quality, uint frameIndex, in FrameSourceConstants source,
                                   ID3D11ShaderResourceView? liveView, ID3D11ShaderResourceView? pictureView)
    {
        // Flip-discard: buffer 0 is always the current back buffer for Direct3D 11.
        if (desktop is not null && desktop.CopyLatestTo(_back, Width, Height)) DesktopFrames++;
        else _gd.Context.ClearRenderTargetView(_rtv, new Vortice.Mathematics.Color4(0, 0, 0, 1));
        var frame = new FrameConstants
        {
            Origin = origin,
            Viewport = new Vector2(logicalWidth, logicalHeight),
            GlobalTime = time,
            GlobalAlpha = 1f,
        };
        frame.Apply(quality, (float)Width / Math.Max(1, logicalWidth), frameIndex);
        frame.Apply(source);
        _gd.Draw(_rtv, Width, Height, quads, frame, liveView, pictureView, clear: false);
        Frames++;
        return _swapChain.Present(0, PresentFlags.None);
    }

    public void Dispose()
    {
        _rtv.Dispose();
        _back.Dispose();
        _swapChain.Dispose();
    }
}
