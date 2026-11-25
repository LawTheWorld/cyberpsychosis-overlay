using Cyberpsychosis.Core.Effects;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>
/// Per-effect frame-source choice for effects that show apparent screen imagery. "Frame source" uses the global
/// source (live screen, custom image or procedural, Settings: FrameSource); "Procedural" keeps this effect on the
/// generated skyline / its own graphics whatever the global source is. The shader reads the flag from Params.W (2).
/// </summary>
public static class FrameSourceParameter
{
    public const string Key = "source";
    public static readonly string[] Choices = ["Frame source", "Procedural"];

    public static ParameterDescriptor Descriptor { get; } = new()
    {
        Key = Key, Label = "Frame source", Kind = ParameterKind.Choice, Default = 0, Choices = Choices,
        Description = "Frame source: the shared source chosen on this page (live screen, your image or procedural). Procedural: always the generated imagery.",
    };

    /// <summary>True when this effect must ignore the shared source.</summary>
    public static bool ForcesProcedural(EffectRenderContext ctx) => ctx.Get(Key) >= 1;

    /// <summary>For effects with their own procedural look: draw source-content copies (custom image or live screen)?</summary>
    public static bool ShowsSourceContent(EffectRenderContext ctx) => ctx.FrameSourceActive && !ForcesProcedural(ctx);

    /// <summary>
    /// A quad showing the frame source: <paramref name="source"/> is the screen rectangle whose content it shows
    /// (live screen) — a picture is fitted into <paramref name="rect"/>. Goes through ctx.Add like every quad.
    /// </summary>
    public static Core.Rendering.QuadInstance Copy(Core.Rendering.RectF rect, Core.Rendering.RectF source, float alpha, float rgbSplit, float time, float seed, float lagMs = 0)
        => new()
        {
            Rect = new(rect.X, rect.Y, rect.Width, rect.Height),
            Color = new(1, 1, 1, alpha),
            Color2 = new(source.X, source.Y, source.Width, source.Height),
            Params = new(rgbSplit, 1, lagMs, 0),
            Params2 = new((int)Core.Rendering.ShaderMode.FrameCopy, seed, 0, time),
        };

    /// <summary>True for effects that expose the frame-source choice (and therefore show the Frame source panel).</summary>
    public static bool Supports(EffectMetadata meta) => meta.Find(Key) is not null;
}
