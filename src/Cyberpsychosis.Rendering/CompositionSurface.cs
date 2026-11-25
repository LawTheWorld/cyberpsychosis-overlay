using System.Numerics;
using Cyberpsychosis.Core.Rendering;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace Cyberpsychosis.Rendering;

/// <summary>
/// A premultiplied-alpha composition swap chain bound to one overlay window through DirectComposition.
/// When the render scale is below 1, the back buffer is smaller and DirectComposition scales it up.
/// </summary>
public sealed class CompositionSurface : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly IDXGISwapChain1 _swapChain;
    private readonly IDCompositionTarget _target;
    private readonly IDCompositionVisual _visual;
    private ID3D11RenderTargetView _rtv;

    public CompositionSurface(GraphicsDevice gd, nint hwnd, int logicalWidth, int logicalHeight, float renderScale)
    {
        _gd = gd;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        RenderScale = Math.Clamp(renderScale, 0.5f, 1f);
        Width = Math.Max(1, (int)MathF.Round(logicalWidth * RenderScale));
        Height = Math.Max(1, (int)MathF.Round(logicalHeight * RenderScale));

        var desc = new SwapChainDescription1
        {
            Width = (uint)Width,
            Height = (uint)Height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = AlphaMode.Premultiplied,
            Flags = SwapChainFlags.None,
        };
        _swapChain = gd.Factory.CreateSwapChainForComposition(gd.Device, desc, null);
        using (var back = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            _rtv = gd.Device.CreateRenderTargetView(back, null);

        _gd.Composition.CreateTargetForHwnd(hwnd, true, out _target).CheckError();
        _visual = gd.Composition.CreateVisual();
        _visual.SetContent(_swapChain).CheckError();
        if (RenderScale < 0.999f)
            _visual.SetTransform(Matrix3x2.CreateScale((float)logicalWidth / Width, (float)logicalHeight / Height)).CheckError();
        _target.SetRoot(_visual).CheckError();
        gd.Composition.Commit().CheckError();
    }

    public int LogicalWidth { get; }
    public int LogicalHeight { get; }
    public int Width { get; }
    public int Height { get; }
    public float RenderScale { get; }

    /// <summary>Renders and presents. Returns the Present result (check for device loss).</summary>
    public Result RenderAndPresent(ReadOnlySpan<QuadInstance> quads, Vector2 origin, float time, RenderQuality quality, uint frameIndex, float globalAlpha = 1f,
                                   in FrameSourceConstants source = default, Vortice.Direct3D11.ID3D11ShaderResourceView? liveView = null,
                                   Vortice.Direct3D11.ID3D11ShaderResourceView? pictureView = null)
    {
        var frame = new FrameConstants
        {
            Origin = origin,
            Viewport = new Vector2(LogicalWidth, LogicalHeight),
            GlobalTime = time,
            GlobalAlpha = globalAlpha,
        };
        frame.Apply(quality, (float)Width / LogicalWidth, frameIndex);
        frame.Apply(source);
        _gd.Draw(_rtv, Width, Height, quads, frame, liveView, pictureView);
        return _swapChain.Present(0, PresentFlags.None);
    }

    public void Dispose()
    {
        try
        {
            _target.SetRoot(null);
            _gd.Composition.Commit();
        }
        catch (SharpGenException) { /* device may already be lost */ }
        _rtv.Dispose();
        _visual.Dispose();
        _target.Dispose();
        _swapChain.Dispose();
    }
}
