using System.Diagnostics;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Audio;

/// <summary>Clock for cooldowns (injectable for tests).</summary>
public interface IAudioClock { double Now { get; } }
public sealed class StopwatchAudioClock : IAudioClock
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    public double Now => _sw.Elapsed.TotalSeconds;
}
public sealed class ManualAudioClock : IAudioClock { public double Now { get; set; } }

/// <summary>Why a trigger did not sound (for tests and the UI).</summary>
public enum TriggerResult { Played, Disabled, Muted, UnknownCue, Cooldown, RateLimited, Paused }

/// <summary>
/// Thread-safe front end. Applies settings (enabled, quiet mode, master/category/effect volume, voice cap),
/// resolves a cue to an imported clip or a generated family, enforces per-cue cooldowns and a per-category rate
/// limit (bursts are dropped, never queued), picks a variation that differs from the previous one and applies
/// seeded pitch/level variation. Effects never call the device directly.
/// </summary>
public sealed class AudioEngine
{
    public const int MaxPerCategoryPerSecond = 6;

    private readonly object _gate = new();
    private readonly Dictionary<string, SoundFamily> _families;
    private readonly Dictionary<string, double> _lastPlay = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _lastVariation = new(StringComparer.Ordinal);
    private readonly Dictionary<AudioCategory, Queue<double>> _recent = new();
    private readonly IAudioClock _clock;
    private readonly Random _rng;
    private GlobalAudioSettings _settings = new();
    private Func<string, float[]?>? _imported;
    private readonly Dictionary<string, float[]> _approvedSamples = new(StringComparer.Ordinal);
    private int _nextHandle = 1;
    private int _effectPreviewHandle;
    private bool _paused;
    private int _atmosphereHandle;
    private bool _session;

    public AudioEngine(IReadOnlyList<SoundFamily> families, IAudioClock? clock = null, int? seed = null)
    {
        _families = families.ToDictionary(f => f.Id, StringComparer.Ordinal);
        _clock = clock ?? new StopwatchAudioClock();
        _rng = seed is { } s ? new Random(s) : new Random();
        foreach (var c in Enum.GetValues<AudioCategory>()) _recent[c] = new Queue<double>();
        ApplySettings(_settings);
    }

    public Mixer Mixer { get; } = new();
    public IReadOnlyCollection<SoundFamily> Families => _families.Values;
    public bool Enabled { get { lock (_gate) return _settings.Enabled; } }
    public long Triggers { get; private set; }

    /// <summary>Applies a profile's audio settings. <paramref name="imported"/> resolves an imported clip id to mono 48 kHz samples.</summary>
    public void ApplySettings(GlobalAudioSettings settings, Func<string, float[]?>? imported = null)
    {
        lock (_gate)
        {
            var packChanged = _settings.SoundPack != settings.SoundPack;
            _settings = settings.Clone().Sanitize();
            if (imported is not null) _imported = imported;
            _approvedSamples.Clear();
            foreach (var (id, review) in _settings.SoundReviews)
                if (review.Status == SoundReviewStatus.Approved && !string.IsNullOrEmpty(review.ClipId)
                    && _imported?.Invoke(review.ClipId) is { Length: > 4 } pcm)
                    _approvedSamples[id] = pcm;
            if (packChanged && _atmosphereHandle != 0) { Mixer.Stop(_atmosphereHandle, 300); _atmosphereHandle = 0; } // re-armed below with the new pack's bed
            var quiet = _settings.QuietMode ? 0.25f : 1f;
            Mixer.MasterGain = _settings.Enabled && _settings.Mode != AudioMode.Muted ? (float)_settings.MasterVolume * quiet : 0f;
            Mixer.EffectsGain = _settings.Mode == AudioMode.Muted ? 0f : (float)_settings.Mix.EffectsVolume;
            Mixer.MaxVoices = _settings.QuietMode ? Math.Min(4, _settings.MaxVoices) : _settings.MaxVoices;
            foreach (var c in Enum.GetValues<AudioCategory>())
                Mixer.SetCategoryGain(c, (float)(_settings.CategoryVolumes.TryGetValue(c.ToString(), out var v) ? v : 1));
            UpdateAtmosphere();
        }
    }

    /// <summary>
    /// Plays a cue. <paramref name="effectId"/> applies that effect's volume; pan −1..1. <paramref name="preview"/>
    /// skips cooldown/rate limits (explicit user action) but still requires audio to be enabled.
    /// </summary>
    public TriggerResult Trigger(string cueId, string? effectId = null, float pan = 0, float gain = 1, int priority = 1,
        bool preview = false, SoundMoment moment = SoundMoment.Activation)
    {
        lock (_gate)
        {
            if (!_settings.Enabled) return TriggerResult.Disabled;
            if (_paused && !preview) return TriggerResult.Paused;
            if (!_families.TryGetValue(cueId, out var fam)) return TriggerResult.UnknownCue;
            var review = effectId is null ? null : _settings.SoundReviews.GetValueOrDefault(effectId);
            if (moment != (review?.Moment ?? SoundMoment.Activation) || review?.Status == SoundReviewStatus.Disabled
                || (!preview && review is { Frequency: < 1 } && _rng.NextDouble() >= review.Frequency))
                return TriggerResult.Muted;
            var effGain = effectId is not null && _settings.EffectVolumes.TryGetValue(effectId, out var ev) ? ev : 1;
            if (effGain <= 0.001 || gain <= 0.001) return TriggerResult.Muted;
            var now = _clock.Now;
            var cooldown = _settings.CooldownMs / 1000.0 * (_settings.QuietMode ? 3 : 1);
            if (!preview && _lastPlay.TryGetValue(cueId, out var last) && now - last < cooldown) return TriggerResult.Cooldown;
            var q = _recent[fam.Category];
            while (q.Count > 0 && now - q.Peek() > 1) q.Dequeue();
            if (!preview && q.Count >= (_settings.QuietMode ? 2 : MaxPerCategoryPerSecond)) return TriggerResult.RateLimited;

            bool importedClip = true;
            float[] data;
            if (review is { Status: SoundReviewStatus.Approved, ClipId.Length: > 0 })
            {
                if (!_approvedSamples.TryGetValue(effectId!, out var sample)) return TriggerResult.UnknownCue;
                data = sample;
            }
            else data = ResolveData(fam, cueId, out importedClip);
            var variation = (float)_settings.Variation;
            var rate = importedClip ? 1f : 1f + (float)(_rng.NextDouble() * 2 - 1) * 0.06f * variation;
            var lvl = 1f - (float)_rng.NextDouble() * 0.25f * variation;
            var g = (float)effGain * gain * lvl;
            var handle = _nextHandle++;
            if (preview && effectId is not null)
            {
                StopEffectPreview();
                _effectPreviewHandle = handle;
            }
            Mixer.Play(data, rate, g, Math.Clamp(pan, -1, 1) * 0.6f, fam.Loop, handle, fam.Category, priority);
            _lastPlay[cueId] = now;
            q.Enqueue(now);
            Triggers++;
            return TriggerResult.Played;
        }
    }

    public (int Handle, double Seconds) PreviewCue(string id, string? effectId = null)
    {
        lock (_gate)
        {
            if (!_settings.Enabled || _settings.Mode == AudioMode.Muted || _paused || !_families.TryGetValue(id, out var family)) return default;
            var review = effectId is null ? null : _settings.SoundReviews.GetValueOrDefault(effectId);
            float[] data;
            if (review is { Status: SoundReviewStatus.Approved, ClipId.Length: > 0 })
            {
                if (!_approvedSamples.TryGetValue(effectId!, out var sample)) return default;
                data = sample;
            }
            else data = ResolveData(family, id, out _);
            var handle = _nextHandle++;
            var gain = effectId is null ? 1f : (float)_settings.EffectVolumes.GetValueOrDefault(effectId, 1);
            Mixer.Play(data, 1, gain, 0, false, handle, family.Category, 4);
            return (handle, data.Length / (double)AudioFormat.SampleRate);
        }
    }

    public (int Handle, double Seconds) PreviewSample(float[] data, string effectId)
    {
        lock (_gate)
        {
            if (!_settings.Enabled || _paused || _settings.Mode == AudioMode.Muted || data.Length == 0) return default;
            var handle = _nextHandle++;
            var gain = (float)_settings.EffectVolumes.GetValueOrDefault(effectId, 1);
            Mixer.Play(data, 1, gain, 0, false, handle, AudioCategory.Glitch, 7);
            return (handle, data.Length / (double)AudioFormat.SampleRate);
        }
    }

    /// <summary>Starts a looping cue (e.g. the Sandevistan active loop). Returns a handle for <see cref="StopLoop"/>, 0 if not played.</summary>
    public int StartLoop(string cueId, float gain = 1)
    {
        lock (_gate)
        {
            if (!_settings.Enabled || _paused || !_families.TryGetValue(cueId, out var fam)) return 0;
            var h = _nextHandle++;
            Mixer.Play(ResolveData(fam, cueId, out _), 1, gain, 0, true, h, fam.Category, 3);
            return h;
        }
    }

    /// <summary>Index of the variation used by the last trigger of a cue (-1 if none). For tests and diagnostics.</summary>
    internal int LastVariation(string cueId) { lock (_gate) return _lastVariation.TryGetValue(cueId, out var v) ? v : -1; }

    public void StopLoop(int handle, float fadeMs = 250) { if (handle != 0) Mixer.Stop(handle, fadeMs); }

    public void StopEffectPreview()
    {
        lock (_gate)
        {
            StopLoop(_effectPreviewHandle, 15);
            _effectPreviewHandle = 0;
        }
    }

    private float[] ResolveData(SoundFamily fam, string cueId, out bool imported)
    {
        imported = false;
        if (_settings.CueAssignments.TryGetValue(cueId, out var clipId) && _imported?.Invoke(clipId) is { Length: > 4 } clip)
        {
            imported = true;
            return clip;
        }
        var n = fam.Variations.Count;
        var prev = _lastVariation.TryGetValue(cueId, out var p) ? p : -1;
        var pick = n == 1 ? 0 : _rng.Next(n - 1);
        if (n > 1 && pick >= prev && prev >= 0) pick++; // never the same variation twice in a row
        if (prev < 0) pick = _rng.Next(n);
        _lastVariation[cueId] = pick;
        return fam.Variations[pick];
    }

    private void UpdateAtmosphere()
    {
        // The legacy atmosphere bed steps aside when the adaptive ambient soundtrack is in the mix.
        var want = _settings.Enabled && _settings.Atmosphere && !_settings.Mode.HasAmbience() && _settings.Mode != AudioMode.Muted && !_paused && _session;
        if (want && _atmosphereHandle == 0
            && (_families.TryGetValue(AudioCueMap.For(_settings.SoundPack).Atmosphere, out var fam) || _families.TryGetValue("atmosphere", out fam)))
        {
            _atmosphereHandle = _nextHandle++;
            Mixer.Play(fam.Variations[0], 1, 0.6f, 0, true, _atmosphereHandle, AudioCategory.Atmosphere, 0);
        }
        else if (!want && _atmosphereHandle != 0)
        {
            Mixer.Stop(_atmosphereHandle, 600);
            _atmosphereHandle = 0;
        }
    }

    /// <summary>App pause: fades the mix out (80 ms) and freezes voices; new triggers are ignored until resume.</summary>
    public void Pause() { lock (_gate) { _paused = true; Mixer.Pause(); } }
    public void Resume() { lock (_gate) { _paused = false; Mixer.Resume(); UpdateAtmosphere(); } }

    /// <summary>Session stop: short fade, then silence.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _paused = false;
            Mixer.Resume();
            Mixer.StopAll(40);
            _atmosphereHandle = 0;
            _session = false;
        }
    }

    /// <summary>Emergency stop: silent from the next audio block, every voice dropped. Never blocks.</summary>
    public void EmergencyStop()
    {
        Mixer.Kill();
        lock (_gate) { _atmosphereHandle = 0; _paused = false; _session = false; }
    }

    /// <summary>Re-arms the atmosphere loop when a session starts (it is never started by settings alone).</summary>
    public void SessionStarted() { lock (_gate) { _session = true; UpdateAtmosphere(); } }
}
