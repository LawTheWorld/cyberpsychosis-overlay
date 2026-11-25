using System.Numerics;
using Cyberpsychosis.Core.Effects;
using Cyberpsychosis.Core.Rendering;
using Cyberpsychosis.Effects.Drawing;
using Cyberpsychosis.Effects.Engine;

namespace Cyberpsychosis.Effects.Advanced;

// These region effects share placement and the safety envelope. Their image transformations are implemented in
// the corresponding shader modes. Modes that transform apparent screen imagery read the shared frame source
// (live screen under the region, custom image or procedural); HUD-style modes draw their own graphics.
internal sealed class RegionSignalEffect : EffectDefinition
{
    public override EffectMetadata Metadata { get; }
    private readonly ShaderMode _mode;

    private RegionSignalEffect(ShaderMode mode, string id, string name, EffectCategory category, string description)
    {
        _mode = mode;
        ParameterDescriptor[] edgeControls = mode == ShaderMode.EdgeLeakage
            ? [new() { Key = "edge", Label = "Leak direction", Kind = ParameterKind.Choice, Choices = ["Auto", "Right", "Left", "Down", "Up"] }]
            : [];
        ParameterDescriptor[] sourceControls = UsesFrameSource(mode) ? [FrameSourceParameter.Descriptor] : [];
        Metadata = new()
        {
            Code = $"X{(int)mode + 10}", Id = id, Name = name, Category = category, Description = description,
            SupportsSoundReview = true, Parameters = [
                ParameterDescriptor.StrengthParam(), ParameterDescriptor.FrequencyParam(1),
                ParameterDescriptor.DurationParam(2.2, 0.8, 6), ParameterDescriptor.CooldownParam(9),
                ParameterDescriptor.OpacityParam(), ParameterDescriptor.SpeedParam(),
                new() { Key = "extent", Label = "Region size", Min = 0.2, Max = 1, Default = 0.72, DisplayScale = 100, Unit = "%" },
                new() { Key = "originX", Label = "Horizontal origin", Default = 0.5, DisplayScale = 100, Unit = "%" },
                new() { Key = "originY", Label = "Vertical origin", Default = 0.5, DisplayScale = 100, Unit = "%" },
                .. edgeControls,
                .. sourceControls,
            ],
        };
    }

    /// <summary>Modes that show apparent screen imagery (and therefore take the frame source).</summary>
    internal static bool UsesFrameSource(ShaderMode mode) => mode is ShaderMode.RecursiveWindowEcho or ShaderMode.VerticalSliceConveyor
        or ShaderMode.SignalInversion or ShaderMode.EdgeLeakage or ShaderMode.TearingRift or ShaderMode.TimeSkip or ShaderMode.PhantomFocus;

    internal static IReadOnlyList<RegionSignalEffect> All { get; } =
    [
        new(ShaderMode.RecursiveWindowEcho, "recursive-window-echo", "Recursive Window Echo", EffectCategory.WindowGlitches,
            "The frame source under the region folds into progressively smaller, delayed insets."),
        new(ShaderMode.VerticalSliceConveyor, "vertical-slice-conveyor", "Vertical Slice Conveyor", EffectCategory.ScreenDistortion,
            "Narrow columns transport fragments of the frame source at different speeds."),
        new(ShaderMode.GhostCascade, "ghost-cascade", "Ghost Cascade", EffectCategory.NeuralHallucinations,
            "Staggered skyline silhouettes break apart across a drifting diagonal."),
        new(ShaderMode.RetinalScanFailure, "retinal-scan-failure", "Retinal Scan Failure", EffectCategory.HudCorruption,
            "A sweeping retinal scan slips out of alignment with its calibration ticks."),
        new(ShaderMode.SignalInversion, "signal-inversion", "Signal Inversion", EffectCategory.DigitalInterference,
            "Local bands reverse the frame source's colour channels as synchronisation drifts."),
        new(ShaderMode.DataRainBurst, "data-rain-burst", "Data Rain Burst", EffectCategory.DigitalInterference,
            "Packets of broken glyphs fall in uneven bursts and vanish mid-column."),
        new(ShaderMode.NeuralPulseRupture, "neural-pulse-rupture", "Neural Pulse Rupture", EffectCategory.NeuralHallucinations,
            "An asymmetric wave fractures into diagnostic ticks around a movable origin."),
        new(ShaderMode.EdgeLeakage, "edge-leakage", "Edge Leakage", EffectCategory.WindowGlitches,
            "Short ribbons pull fragments of the frame source out of a tracked region boundary."),
        new(ShaderMode.TearingRift, "tearing-rift", "Tearing Rift", EffectCategory.ScreenDistortion,
            "A jagged diagonal seam splits open around displaced fragments of the frame source."),
        new(ShaderMode.TimeSkip, "time-skip", "Time Skip", EffectCategory.ScreenDistortion,
            "Held strips of the frame source jump ahead and realign."),
        new(ShaderMode.PhantomFocus, "phantom-focus", "Phantom Focus", EffectCategory.HudCorruption,
            "A local defocused lens separates colour channels as its focus marks converge."),
    ];

    public override EffectInstance CreateInstance(SpawnContext ctx) => new RegionInstance(ctx, _mode);

    private sealed class RegionInstance : EffectInstance
    {
        private readonly RegionTarget _target;
        private readonly ShaderMode _mode;
        public RegionInstance(SpawnContext spawn, ShaderMode mode) : base(spawn)
        {
            _target = RegionTarget.Pick(spawn, Random, 0.35f, 0.78f);
            _mode = mode;
        }

        public override bool IsLargeArea => true;

        public override void Render(EffectRenderContext ctx)
        {
            var bounds = _target.Current(ctx);
            var extent = ctx.Get("extent");
            var width = MathF.Min(bounds.Width * extent, Surface.Bounds.Width * 0.72f);
            var height = MathF.Min(bounds.Height * extent, Surface.Bounds.Height * 0.72f);
            var x = bounds.X + (bounds.Width - width) * ctx.Get("originX");
            var y = bounds.Y + (bounds.Height - height) * ctx.Get("originY");
            var parameterZ = ctx.Get("originX");
            var usesSource = UsesFrameSource(_mode);
            if (_mode == ShaderMode.EdgeLeakage)
            {
                var edge = (int)ctx.Get("edge");
                if (edge == 0) edge = Surface.Bounds.Right - bounds.Right >= bounds.X - Surface.Bounds.X ? 1 : 2;
                if (edge <= 2)
                {
                    width *= 0.44f;
                    x = edge == 1 ? bounds.Right - width * 0.25f : bounds.X - width * 0.75f;
                }
                else
                {
                    height *= 0.44f;
                    y = edge == 3 ? bounds.Bottom - height * 0.25f : bounds.Y - height * 0.75f;
                }
                parameterZ = edge;
            }
            ctx.Add(new QuadInstance
            {
                Rect = new(x, y, width, height),
                Color = new(1, 1, 1, 0.32f + 0.5f * ctx.Strength),
                Color2 = usesSource ? new(x, y, width, height) : default, // source = the screen under the region
                Params = new(ctx.Strength, (float)ctx.Quality, parameterZ,
                             usesSource ? (FrameSourceParameter.ForcesProcedural(ctx) ? 2 : 0) : ctx.Get("originY")),
                Params2 = new((int)_mode, Seed, 0, ctx.ReducedMotion ? 0.65f : ctx.Time),
            });
        }
    }
}
