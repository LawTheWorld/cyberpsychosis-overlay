using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Effects.Engine;

/// <summary>
/// Frame-source helpers for effects that show apparent screen imagery (<see cref="EffectMetadata.UsesFrameSource"/>).
/// The source itself is global (<c>Global.FrameSource</c>: one mode for every compatible effect, plus optional
/// per-effect overrides) and is resolved into <see cref="ResolvedEffectConfig.FrameSource"/>; effects never store it
/// in the visual profile. The shader reads the per-quad choice from Params.W (see <see cref="Flag"/>) and falls back
/// to procedural imagery when that source is not available (no consent, no image, capture failed).
/// </summary>
public static class FrameSourceParameter
{
    /// <summary>Params.W values read by the shader's FrameSource(): procedural, custom image, live screen.</summary>
    public const float ProceduralFlag = 2, PictureFlag = 3, LiveFlag = 4;

    public static FrameSourceMode Mode(EffectRenderContext ctx) => ctx.Config.FrameSource;

    /// <summary>True when this effect draws procedural imagery (its override or the global source is Procedural).</summary>
    public static bool ForcesProcedural(EffectRenderContext ctx) => Mode(ctx) == FrameSourceMode.Procedural;

    /// <summary>For effects with their own procedural look: draw source-content copies (custom image or live screen)?</summary>
    public static bool ShowsSourceContent(EffectRenderContext ctx) => !ForcesProcedural(ctx);

    /// <summary>The Params.W flag for this effect's quads.</summary>
    public static float ShaderFlag(EffectRenderContext ctx) => Flag(Mode(ctx));

    public static float Flag(FrameSourceMode mode) => mode switch
    {
        FrameSourceMode.LiveScreen => LiveFlag,
        FrameSourceMode.CustomImage => PictureFlag,
        _ => ProceduralFlag,
    };

    /// <summary>
    /// A quad showing the frame source: <paramref name="source"/> is the screen rectangle whose content it shows
    /// (live screen) — a picture is fitted into <paramref name="rect"/>. Goes through ctx.Add like every quad.
    /// </summary>
    public static Core.Rendering.QuadInstance Copy(Core.Rendering.RectF rect, Core.Rendering.RectF source, float alpha, float rgbSplit, float time, float seed,
                                                   float sourceFlag, float lagMs = 0)
        => new()
        {
            Rect = new(rect.X, rect.Y, rect.Width, rect.Height),
            Color = new(1, 1, 1, alpha),
            Color2 = new(source.X, source.Y, source.Width, source.Height),
            Params = new(rgbSplit, 1, lagMs, sourceFlag),
            Params2 = new((int)Core.Rendering.ShaderMode.FrameCopy, seed, 0, time),
        };

    /// <summary>True for effects that take the frame source (they show the source row in their inspector).</summary>
    public static bool Supports(EffectMetadata meta) => meta.UsesFrameSource;
}
