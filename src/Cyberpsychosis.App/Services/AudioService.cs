using Cyberpsychosis.Audio;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Sandevistan;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Cyberpsychosis.App.Services;

/// <summary>
/// Audio integration: renders the original sound pack in the background, maps engine moments to cues
/// (<see cref="IAudioEventSink"/>, called on the render thread), and plays the mix through a shared-mode WASAPI
/// stream on the default device. Never exclusive mode, never touches Windows/device volume. The device stream
/// exists only while audio is enabled and something can sound (session or preview); it closes after 10 s idle.
/// Default-device changes and device errors reopen the stream; persistent failure disables audio with a status.
/// </summary>
public sealed class AudioService : IAudioEventSink, IDisposable
{
    private readonly object _gate = new();
    private readonly AudioLibrary _library = new();
    private AudioEngine? _engine;
    private WasapiOut? _out;
    private MMDeviceEnumerator? _enumerator;
    private DeviceNotifications? _notifications;
    private AudioSettings _settings = new();
    private volatile bool _session;
    private int _sandevistanLoop;
    private DateTime _lastSound = DateTime.MinValue;
    private readonly Timer _idleTimer;
    private int _failures;

    public AudioService()
    {
        _idleTimer = new Timer(_ => IdleCheck(), null, 2000, 2000);
        _library.Load();
        // Render the sound pack off the UI thread (~0.5 s); triggers before it is ready are silently ignored.
        Task.Run(() =>
        {
            try
            {
                var bank = SoundBank.RenderAll();
                var library = SampleLibrary.Load(SampleLibrary.DefaultDirectory, out var problems);
                LibraryProblems = problems;
                LibraryAvailable = library.Count > 0;
                foreach (var p in problems) Log.Warn($"Sound library: {p}");
                if (library.Count > 0) Log.Info($"Sound library loaded: {library.Count} families, {library.Sum(f => f.Variations.Count)} files.");
                var engine = new AudioEngine(bank.Concat(library).ToList());
                lock (_gate)
                {
                    engine.ApplySettings(_settings, _library.Resolve);
                    _engine = engine;
                }
                Log.Info($"Sound pack rendered: {bank.Count} families, {bank.Sum(b => b.Variations.Count)} variations.");
            }
            catch (Exception ex) { Log.Error("Sound pack rendering failed; audio unavailable", ex); Status = "ERROR — sound pack could not be generated"; }
        });
    }

    public AudioLibrary Library => _library;
    public AudioEngine? Engine => _engine;
    public string Status { get; private set; } = "OFF";
    public string? DeviceName { get; private set; }
    public int ActiveVoices => _engine?.Mixer.ActiveVoices ?? 0;
    public float Peak => _out is null ? 0 : _engine?.Mixer.Peak ?? 0;
    public bool Ready => _engine is not null;
    /// <summary>True once the bundled ElevenLabs library loaded at least one family.</summary>
    public bool LibraryAvailable { get; private set; }
    public IReadOnlyList<string> LibraryProblems { get; private set; } = Array.Empty<string>();
    /// <summary>Cue set of the active pack (falls back to the original pack if the library is missing).</summary>
    public CueSet Cues => _settings.SoundPack == AudioCueMap.LibraryPack && (LibraryAvailable || _engine is null) ? AudioCueMap.Library : AudioCueMap.Original;

    public void Apply(AudioSettings settings)
    {
        lock (_gate)
        {
            _settings = settings.Clone().Sanitize();
            _engine?.ApplySettings(_settings, _library.Resolve);
            if (!_settings.Enabled) CloseOutput("OFF");
            else if (_session) EnsureOutput();
            else if (_out is null) Status = "READY — opens the audio device when effects or a preview play";
        }
    }

    // ------------------------------------------------------------------ host lifecycle

    public void SessionStarted() { _session = true; lock (_gate) { if (_settings.Enabled) EnsureOutput(); _engine?.SessionStarted(); } }
    public void SessionStopped() { _session = false; _engine?.Stop(); StopSandevistanLoop(); }
    public void Pause() => _engine?.Pause();
    public void Resume() => _engine?.Resume();

    /// <summary>Thread-safe and non-blocking: silences the next audio block.</summary>
    public void EmergencyStop()
    {
        _session = false;
        _sandevistanLoop = 0;
        _engine?.EmergencyStop();
    }

    /// <summary>Audio Studio preview: plays one cue now (audio must be enabled).</summary>
    public TriggerResult Preview(string cueId)
    {
        lock (_gate)
        {
            if (_engine is null) return TriggerResult.UnknownCue;
            if (!_settings.Enabled) return TriggerResult.Disabled;
            EnsureOutput();
        }
        _lastSound = DateTime.UtcNow;
        return _engine.Trigger(cueId, preview: true, priority: 4);
    }

    // ------------------------------------------------------------------ IAudioEventSink (render thread)

    public void EffectStarted(string effectId, float pan, bool preview)
    {
        if (Cues.ForEffect(effectId) is not { } cue) return;
        Play(cue, effectId, pan, preview ? 4 : 1, preview);
    }

    public void EpisodeStarted(string episodeId, int complexity)
    {
        var c = Cues;
        Play(episodeId.StartsWith("neural-collapse", StringComparison.Ordinal) ? c.NeuralCollapseStart
            : complexity >= 3 ? c.EpisodeHeavyStart : c.EpisodeStart, null, 0, 2, false);
    }

    public void EpisodeEnded() => Play(Cues.Recovery, null, 0, 2, false);
    public void DirectorEventStarted(string name) => Play(Cues.EventStart, null, 0, 2, false);
    public void Stabilized() => Play(Cues.Recovery, null, 0, 2, false);
    // Timeline/episode audio lanes store original-pack ids; the active pack translates them.
    public void TimelineCue(string cueId) => Play(Cues.Resolve(cueId), null, 0, 3, false);

    public void SandevistanPhaseChanged(SandevistanPhase phase)
    {
        var e = _engine;
        if (e is null) return;
        switch (phase)
        {
            case SandevistanPhase.Activating:
                Play(Cues.SandevistanActivate, "sandevistan", 0, 4, false);
                StopSandevistanLoop();
                if (_settings.Enabled && (!_settings.EffectVolumes.TryGetValue("sandevistan", out var v) || v > 0))
                    _sandevistanLoop = e.StartLoop(Cues.SandevistanLoop, 0.55f * (float)(_settings.EffectVolumes.GetValueOrDefault("sandevistan", 1)));
                break;
            case SandevistanPhase.Deactivating:
                StopSandevistanLoop();
                Play(Cues.SandevistanDeactivate, "sandevistan", 0, 4, false);
                break;
            case SandevistanPhase.Idle or SandevistanPhase.Cooldown:
                StopSandevistanLoop(60);
                break;
        }
    }

    private void StopSandevistanLoop(float fadeMs = 300)
    {
        var h = Interlocked.Exchange(ref _sandevistanLoop, 0);
        _engine?.StopLoop(h, fadeMs);
    }

    private void Play(string cue, string? effectId, float pan, int priority, bool preview)
    {
        var e = _engine;
        if (e is null || !_settings.Enabled) return;
        if (_out is null) lock (_gate) EnsureOutput(); // previews and first sounds open the device on demand
        if (e.Trigger(cue, effectId, pan, 1, priority, preview) == TriggerResult.Played) _lastSound = DateTime.UtcNow;
    }

    // ------------------------------------------------------------------ device

    private void EnsureOutput()
    {
        if (_out is not null || _engine is null || !_settings.Enabled) return;
        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            if (_notifications is null)
            {
                _notifications = new DeviceNotifications(this);
                _enumerator.RegisterEndpointNotificationCallback(_notifications);
            }
            var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            DeviceName = device.FriendlyName;
            var o = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
            o.Init(new MixerProvider(_engine.Mixer));
            o.PlaybackStopped += OnPlaybackStopped;
            o.Play();
            _out = o;
            _failures = 0;
            Status = $"PLAYING ON {DeviceName}";
            Log.Info($"Audio output opened (shared mode, 40 ms) on '{DeviceName}'.");
        }
        catch (Exception ex)
        {
            _out = null;
            _failures++;
            Status = "NO AUDIO DEVICE — " + ex.Message;
            Log.Warn($"Audio output unavailable: {ex.Message}");
        }
    }

    private void CloseOutput(string status)
    {
        var o = _out;
        _out = null;
        Status = status;
        if (o is null) return;
        try { o.PlaybackStopped -= OnPlaybackStopped; o.Stop(); o.Dispose(); }
        catch (Exception ex) { Log.Warn($"Audio output close failed: {ex.Message}"); }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null) return;
        Log.Warn($"Audio device stopped with an error: {e.Exception.Message}. Reopening.");
        Reopen();
    }

    internal void Reopen()
    {
        Task.Run(async () =>
        {
            await Task.Delay(500);
            lock (_gate)
            {
                CloseOutput("REOPENING");
                if (_failures > 3) { Status = "AUDIO DEVICE FAILED REPEATEDLY — toggle audio off and on to retry"; return; }
                if (_settings.Enabled && (_session || DateTime.UtcNow - _lastSound < TimeSpan.FromSeconds(10))) EnsureOutput();
                else Status = "READY";
            }
        });
    }

    private void IdleCheck()
    {
        lock (_gate)
        {
            if (_out is not null && !_session && ActiveVoices == 0 && DateTime.UtcNow - _lastSound > TimeSpan.FromSeconds(10))
                CloseOutput(_settings.Enabled ? "READY — device released while idle" : "OFF");
        }
    }

    public void Dispose()
    {
        _idleTimer.Dispose();
        _engine?.EmergencyStop();
        lock (_gate)
        {
            CloseOutput("OFF");
            try { if (_notifications is not null) _enumerator?.UnregisterEndpointNotificationCallback(_notifications); } catch { }
            _enumerator?.Dispose();
        }
    }

    private sealed class MixerProvider(Mixer mixer) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioFormat.SampleRate, AudioFormat.Channels);
        public int Read(float[] buffer, int offset, int count) => mixer.Read(buffer, offset, count);
    }

    private sealed class DeviceNotifications(AudioService owner) : IMMNotificationClient
    {
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) { Log.Info("Default audio device changed."); owner.Reopen(); }
        }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
