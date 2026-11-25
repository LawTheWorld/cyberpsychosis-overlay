using System.Numerics;
using System.Runtime.InteropServices;
using Cyberpsychosis.Core.Rendering;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Cyberpsychosis.Rendering;

/// <summary>
/// Renders quads with the exact same shader pipeline as the overlay into an offscreen texture and reads
/// the pixels back (premultiplied BGRA). Used for the in-app effect monitor; never touches the screen.
/// </summary>
public sealed class OffscreenTarget : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly ID3D11Texture2D _texture;
    private readonly ID3D11RenderTargetView _rtv;
    private readonly ID3D11Texture2D _staging;

    public OffscreenTarget(GraphicsDevice gd, int width, int height)
    {
        _gd = gd;
        Width = width;
        Height = height;
        var desc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget,
        };
        _texture = gd.Device.CreateTexture2D(desc);
        _rtv = gd.Device.CreateRenderTargetView(_texture, null);
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        _staging = gd.Device.CreateTexture2D(desc);
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;

    /// <summary>Renders the quads (logical coordinate space <paramref name="logicalSize"/>) and copies pixels into <paramref name="destination"/>.</summary>
    public unsafe void RenderAndRead(ReadOnlySpan<QuadInstance> quads, Vector2 origin, Vector2 logicalSize, float time, Span<byte> destination,
                                     RenderQuality? quality = null, uint frameIndex = 0,
                                     in FrameSourceConstants source = default, ID3D11ShaderResourceView? liveView = null,
                                     ID3D11ShaderResourceView? pictureView = null)
    {
        if (destination.Length < Stride * Height) throw new ArgumentException("Destination buffer too small.", nameof(destination));
        var frame = new FrameConstants { Origin = origin, Viewport = logicalSize, GlobalTime = time, GlobalAlpha = 1 };
        frame.Apply(quality ?? RenderQuality.FromSlider(70), Width / logicalSize.X, frameIndex);
        frame.Apply(source);
        _gd.Draw(_rtv, Width, Height, quads, frame, liveView, pictureView);
        var ctx = _gd.Context;
        ctx.CopyResource(_staging, _texture);
        var mapped = ctx.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var src = (byte*)mapped.DataPointer;
            for (var y = 0; y < Height; y++)
                new ReadOnlySpan<byte>(src + y * mapped.RowPitch, Stride).CopyTo(destination.Slice(y * Stride, Stride));
        }
        finally
        {
            ctx.Unmap(_staging, 0);
        }
    }

    public void Dispose()
    {
        _staging.Dispose();
        _rtv.Dispose();
        _texture.Dispose();
    }
}
