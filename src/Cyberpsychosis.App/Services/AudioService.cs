using System.IO;
using Cyberpsychosis.Audio;
using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Audio.Streaming;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Model;
using Cyberpsychosis.Effects.Engine;
using Cyberpsychosis.Effects.Sandevistan;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Cyberpsychosis.App.Services;

/// <summary>Output device choice for the UI.</summary>
public sealed record OutputDeviceOption(string Id, string Name);

/// <summary>
/// Audio integration. Three buses feed one mixer and limiter:
/// <list type="bullet">
/// <item><b>Effects</b> — the sound pack, synced to engine moments (<see cref="IAudioEventSink"/>, render thread).</item>
/// <item><b>Adaptive ambience</b> — five streamed soundtrack bands chosen from the engine's authoritative intensity with
/// hysteresis + hold, crossfaded with the configured curve (<see cref="AmbientBandSelector"/>, <see cref="AmbientBandMixer"/>).</item>
/// <item><b>User music</b> — the <see cref="MusicPlayer"/> deck (local files only).</item>
/// </list>
/// Music and ambience each run through a <see cref="MusicProcessor"/>; the <see cref="AudioCoordinator"/> turns visual
/// moments into distortion with priorities and recovery. Output is shared-mode WASAPI (never exclusive, never touches
/// Windows/device volume) on the default or a chosen device; it exists only while something can sound and closes after
/// 10 s idle. Default-device changes and device errors reopen the stream; persistent failure disables output with a status.
/// </summary>
public sealed partial class AudioService : IAudioEventSink, IDisposable
{
    private readonly object _gate = new();
    private readonly AudioLibrary _library = new();
    private readonly StreamFeeder _feeder = new();
    private readonly StreamDeck[] _ambientDecks;
    private readonly string?[] _ambientLoaded = new string?[AmbientSettings.Bands];
    private readonly DateTime[] _ambientSilentSince = new DateTime[AmbientSettings.Bands];
    private readonly IAudioClock _clock = new StopwatchAudioClock();
    private AudioEngine? _engine;
    private WasapiOut? _out;
    private string? _outDeviceId;
    private MMDeviceEnumerator? _enumerator;
    private DeviceNotifications? _notifications;
    private volatile GlobalAudioSettings _settings = new();
    private AudioOutputSettings _output = new();
    private AmbientTrackSettings _tracks = new();
    private volatile bool _session, _paused;
    private int _sandevistanLoop;
    private DateTime _lastSound = DateTime.MinValue;
    private readonly Timer _idleTimer, _controlTimer;
    private int _failures;
    private int _ambientTarget = -1;
    private volatile int _previewBand = -1;
    private readonly StreamDeck _auditionDeck = new("preview");
    private double _lastTick;
    private int _controlBusy;

    public AudioService()
    {
        MusicDeck = new StreamDeck("music");
        _ambientDecks = Enumerable.Range(1, AmbientSettings.Bands).Select(i => new StreamDeck("ambient-" + i)).ToArray();
        _feeder.Register(MusicDeck);
        _feeder.Register(_auditionDeck);
        foreach (var d in _ambientDecks) _feeder.Register(d);
        Ambient = new AmbientBandMixer(_ambientDecks);
        MusicFx = new MusicProcessor(11);
        AmbientFx = new MusicProcessor(29);
        Coordinator = new AudioCoordinator(_clock, MusicFx.Send, AmbientFx.Send);
        Catalog = AmbientCatalog.Load(AmbientCatalog.DefaultDirectory);
        foreach (var p in Catalog.Problems) Log.Info($"Ambient pack: {p}");
        Player = new MusicPlayer(MusicDeck, MusicFx, () => { lock (_gate) EnsureOutput(); });
        _idleTimer = new Timer(_ => IdleCheck(), null, 2000, 2000);
        _controlTimer = new Timer(_ => ControlTick(), null, 100, 50);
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
                engine.Mixer.MusicBus = new ProcessedBus(new MusicInput(this), MusicFx, MusicDeck.DropBuffered);
                engine.Mixer.AmbientBus = new ProcessedBus(Ambient, AmbientFx, Ambient.Kill);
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
    public MusicPlayer Player { get; }
    public StreamDeck MusicDeck { get; }
    public AmbientBandMixer Ambient { get; }
    public MusicProcessor MusicFx { get; }
    public MusicProcessor AmbientFx { get; }
    public AudioCoordinator Coordinator { get; }
    public AmbientBandSelector Selector { get; } = new();
    public AmbientCatalog Catalog { get; private set; }
    /// <summary>Authoritative intensity (0..1) — the host connects the engine's <c>LiveIntensity</c>.</summary>
    public Func<double>? IntensitySource { get; set; }
    public string Status { get; private set; } = "OFF";
    public string? DeviceName { get; private set; }
    public int ActiveVoices => _engine?.Mixer.ActiveVoices ?? 0;
    public float Peak => _out is null ? 0 : _engine?.Mixer.Peak ?? 0;
    public bool Ready => _engine is not null;
    public bool SessionActive => _session;
    /// <summary>True once the bundled ElevenLabs library loaded at least one family.</summary>
    public bool LibraryAvailable { get; private set; }
    public IReadOnlyList<string> LibraryProblems { get; private set; } = Array.Empty<string>();
    /// <summary>Cue set of the active pack (falls back to the original pack if the library is missing).</summary>
    public CueSet Cues => _settings.SoundPack == AudioCueMap.LibraryPack && (LibraryAvailable || _engine is null) ? AudioCueMap.Library : AudioCueMap.Original;
    /// <summary>Band the ambience is heading to (−1 = none), and the band being previewed.</summary>
    public int AmbientTargetBand => _ambientTarget;
    public int PreviewBand => _previewBand;
    public string AmbientStatus { get; private set; } = "";

    public void Apply(GlobalAudioSettings settings)
    {
        lock (_gate)
        {
            var previous = _settings;
            var s = settings.Clone().Sanitize();
            if (!s.Enabled || s.Mode != previous.Mode) StopAudioPreview();
            _settings = s;
            _engine?.ApplySettings(s, _library.Resolve);
            MusicFx.Params.Apply(s.Distortion);
            AmbientFx.Params.Apply(s.Distortion);
            Coordinator.Apply(s.Distortion, s.Enabled ? s.Mode : AudioMode.Muted);
            Coordinator.ApplyAutomation(s.Reactive, s.Takeover, s.Sandevistan);
            if (previous.Mode != s.Mode || previous.Enabled != s.Enabled || (previous.Distortion.Enabled && !s.Distortion.Enabled)) Coordinator.RecoverAll((float)s.Distortion.RecoverySeconds);
            for (var i = 0; i < AmbientSettings.Bands; i++)
            {
                Ambient.SetVolume(i, (float)s.Ambient.BandVolumes[i]);
                _ambientDecks[i].Loop = s.Ambient.BandLoop[i];
            }
            if (!s.Enabled) { Player.PauseForMode(); CloseOutput("OFF"); }
            else if (!s.Mode.HasMusic()) Player.PauseForMode();
            if (s.Enabled && (_session || Player.IsPlaying)) EnsureOutput();
            else if (s.Enabled && _out is null) Status = "READY — opens the audio device when something plays";
        }
    }

    /// <summary>Machine-level output and ambient replacement settings.</summary>
    public void ApplyGlobal(AudioOutputSettings output, AmbientTrackSettings tracks)
    {
        lock (_gate)
        {
            var o = output.Clone().Sanitize();
            var deviceChanged = o.DeviceId != _output.DeviceId || o.BufferMs != _output.BufferMs;
            _output = o;
            var t = tracks.Clone().Sanitize();
            for (var i = 0; i < AmbientSettings.Bands; i++)
                if (t.Replacements[i] != _tracks.Replacements[i]) UnloadBand(i); // reloaded with the new file on next use
            _tracks = t;
            if (deviceChanged && _out is not null) { CloseOutput("SWITCHING DEVICE"); EnsureOutput(); }
        }
    }

    // ------------------------------------------------------------------ host lifecycle

    public void SessionStarted()
    {
        StopAudioPreview();
        _session = true;
        _paused = false;
        Selector.Reset();
        lock (_gate) { if (_settings.Enabled) EnsureOutput(); _engine?.SessionStarted(); }
        EnsureSessionMusic();
    }

    public void EnsureSessionMusic()
    {
        var s = _settings;
        if (_session && !_paused && s.Enabled && s.Mode.HasMusic() && s.MasterVolume > 0
            && !Player.IsPlaying && Player.Current is not null) Player.Play();
    }

    public void SessionStopped()
    {
        var wasRunning = _session;
        StopAudioPreview();
        _session = false;
        _paused = false;
        _engine?.Stop();
        StopSandevistanLoop();
        Coordinator.RecoverAll(0.4f);
        if (wasRunning && !_settings.Player.KeepPlayingAfterSession) Player.Pause();
    }

    public void Pause() { StopAudioPreview(); _paused = true; Coordinator.RecoverAll(0.2f); _engine?.Pause(); }
    public void Resume() { _paused = false; _engine?.Resume(); }

    /// <summary>Thread-safe and non-blocking: silences the next audio block (effects, ambience and music).</summary>
    public void EmergencyStop()
    {
        _session = false;
        _paused = false;
        _sandevistanLoop = 0;
        _previewBand = -1;
        _engine?.EmergencyStop();
        StopAudioPreview();
        Coordinator.Reset();
        Player.EmergencyStop();
        Ambient.SetTarget(-1, 0.05f, CrossfadeCurve.Linear);
        _ambientTarget = -1;
    }

    /// <summary>Bundled approved track or the user's replacement for a band (null = none available).</summary>
    public string? TrackPath(int band)
    {
        var r = _tracks.Replacements[band];
        if (r.Length > 0 && File.Exists(r)) return r;
        return Catalog.ApprovedPath(band);
    }

    public bool HasReplacement(int band) => _tracks.Replacements[band].Length > 0;

    // ------------------------------------------------------------------ control loop (timer thread, ~20 Hz)

    private void ControlTick()
    {
        if (Interlocked.Exchange(ref _controlBusy, 1) == 1) return;
        try
        {
            var now = _clock.Now;
            var dt = _lastTick > 0 ? Math.Clamp(now - _lastTick, 0, 0.5) : 0.05;
            _lastTick = now;
            var s = _settings;
            var mixer = _engine?.Mixer;
            Player.Poll();
            Coordinator.MusicPlaying = s.Enabled && s.Mode.HasMusic() && (Player.IsPlaying || _auditioning);
            Coordinator.Tick();

            // ---- ambient band
            PollPreview();
            var preview = _previewBand;
            var wantSession = s.Enabled && s.Mode.HasAmbience() && _session && !_paused;
            int target;
            if (preview >= 0) target = preview;
            else if (wantSession)
            {
                var previous = Selector.Band;
                Selector.Update(IntensitySource?.Invoke() ?? 0, dt, s.Ambient.HysteresisPercent / 100.0, s.Ambient.HoldSeconds);
                target = Selector.Band;
                if (target == 4 && previous != target) Coordinator.OnCyberpsychoBand();
            }
            else { if (!_session) Selector.Reset(); target = -1; }
            if (target != _ambientTarget)
            {
                var old = _ambientTarget;
                if (target >= 0) LoadBand(target);
                Ambient.SetTarget(target, target < 0 ? 2.5f : old < 0 ? 2.0f : (float)s.Ambient.CrossfadeSeconds, s.Ambient.Curve);
                if (Coordinator.Phase == TakeoverPhase.None && s.Ambient.GlitchTransitions && old >= 0 && target >= 0 && preview < 0)
                {
                    AmbientFx.Trigger(DistortionKind.Stutter, 0.8f, 0.01f, 0.45f, 0.2f);
                    AmbientFx.Trigger(DistortionKind.Dropout, 0.6f, 0.02f, 0.35f, 0.25f);
                }
                if (target >= 0) Log.Info($"Ambience → band {target + 1} ({AmbientBandSelector.BandName(target)}){(preview >= 0 ? " [preview]" : "")}.");
                _ambientTarget = target;
            }
            for (var i = 0; i < AmbientSettings.Bands; i++)
            {
                if (Ambient.Active(i)) { _ambientSilentSince[i] = DateTime.MaxValue; continue; }
                if (_ambientSilentSince[i] == DateTime.MaxValue) _ambientSilentSince[i] = DateTime.UtcNow;
                else if (_ambientLoaded[i] is not null && DateTime.UtcNow - _ambientSilentSince[i] > TimeSpan.FromSeconds(15)) UnloadBand(i);
            }
            AmbientStatus = target >= 0
                ? $"BAND {target + 1} · {AmbientBandSelector.BandName(target)}{(preview >= 0 ? " · PREVIEW" : "")}{(TrackPath(target) is null ? " · NO APPROVED TRACK" : "")}"
                : s.Mode.HasAmbience() ? (_session ? (_paused ? "PAUSED" : "WAITING") : "STARTS WITH THE EFFECTS") : "NOT IN THIS AUDIO MODE";

            // ---- bus levels
            if (mixer is not null)
            {
                var on = s.Enabled && s.Mode != AudioMode.Muted;
                mixer.AmbientGain = on && target >= 0 ? (float)s.Mix.AmbientVolume : 0f;
                mixer.MusicGain = on && ((_auditioning) || (s.Mode.HasMusic() && Player.IsPlaying)) ? (float)s.Mix.MusicVolume : 0f;
                mixer.MusicModifier = Coordinator.MusicGain;
                mixer.AmbientModifier = Coordinator.AmbientGain;
                mixer.Ducking = (float)s.Mix.Ducking;
                mixer.AmbientBoost = Coordinator.AmbientBoost(s.Mix.EpisodeBoostDb);
                if ((Player.IsPlaying || _auditioning || target >= 0) && on) { _lastSound = DateTime.UtcNow; if (_out is null) lock (_gate) EnsureOutput(); }
            }
        }
        catch (Exception ex) { Log.Warn($"Audio control tick: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _controlBusy, 0); }
    }

    private void LoadBand(int band)
    {
        var path = TrackPath(band);
        if (path is null || _ambientLoaded[band] == path) return;
        try
        {
            _ambientDecks[band].Load(new FileAudioDecoder(path), _settings.Ambient.BandLoop[band]);
            _ambientLoaded[band] = path;
            _feeder.Wake();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException
                                   or System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            Log.Warn($"Ambient band {band + 1} could not be opened: {ex.Message}");
            _ambientLoaded[band] = null;
        }
    }

    private void UnloadBand(int band)
    {
        if (_ambientLoaded[band] is null) return;
        _ambientDecks[band].Unload();
        _ambientLoaded[band] = null;
    }

    // ------------------------------------------------------------------ IAudioEventSink (render thread)

    public void EffectStarted(string effectId, float pan, bool preview)
    {
        if (!preview) Coordinator.OnEffect(effectId);
        EffectMoment(effectId, SoundMoment.Activation, pan, preview);
    }

    public SoundMoment CueMoment(string id) => _settings.SoundReviews.GetValueOrDefault(id)?.Moment ?? SoundMoment.Activation;
    public void EffectPreviewsStopped() => _engine?.StopEffectPreview();

    public void EffectMoment(string id, SoundMoment moment, float pan, bool preview)
    {
        if (_paused || CueMoment(id) != moment || Cues.ForEffect(id) is not { } cue) return;
        Play(cue, id, pan, preview ? 4 : 1, preview, moment);
    }

    public void EpisodeStarted(string episodeId, int complexity)
    {
        Coordinator.OnEpisodeStarted(complexity, episodeId);
        var c = Cues;
        Play(episodeId.StartsWith("neural-collapse", StringComparison.Ordinal) ? c.NeuralCollapseStart
            : complexity >= 3 ? c.EpisodeHeavyStart : c.EpisodeStart, null, 0, 2, false);
    }

    public void EpisodeEnded() { Coordinator.OnEpisodeEnded(); Play(Cues.Recovery, null, 0, 2, false); }
    public void DirectorEventStarted(string name) { Coordinator.OnDirectorEvent(); Play(Cues.EventStart, null, 0, 2, false); }
    public void Stabilized() { Coordinator.OnStabilized(); Play(Cues.Recovery, null, 0, 2, false); }
    // Timeline/episode audio lanes store original-pack ids; the active pack translates them.
    public void TimelineCue(string cueId)
    {
        if (cueId == "breakdown") Coordinator.OnTimelineBreakdown();
        Play(Cues.Resolve(cueId), null, 0, 3, false);
    }

    public void SandevistanPhaseChanged(SandevistanPhase phase) => SandevistanPhaseChanged(phase, SandevistanSource.Manual);

    public void SandevistanPhaseChanged(SandevistanPhase phase, SandevistanSource source)
    {
        var e = _engine;
        // Music/ambience time dilation follows the same lifecycle for manual, automatic, timeline and episode engagements.
        switch (phase)
        {
            case SandevistanPhase.Activating: Coordinator.OnSandevistanEngaged(source is SandevistanSource.Manual or SandevistanSource.Timeline); break;
            case SandevistanPhase.Deactivating or SandevistanPhase.Idle or SandevistanPhase.Cooldown: Coordinator.OnSandevistanReleased(); break;
        }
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

    private void Play(string cue, string? effectId, float pan, int priority, bool preview, SoundMoment moment = SoundMoment.Activation)
    {
        var e = _engine;
        if (e is null || !_settings.Enabled) return;
        if (_out is null) lock (_gate) EnsureOutput(); // previews and first sounds open the device on demand
        if (e.Trigger(cue, effectId, pan, 1, priority, preview, moment) == TriggerResult.Played) _lastSound = DateTime.UtcNow;
    }

    // ------------------------------------------------------------------ device

    /// <summary>Active render devices (empty list if enumeration fails).</summary>
    public IReadOnlyList<OutputDeviceOption> ListOutputDevices()
    {
        var list = new List<OutputDeviceOption> { new("", "WINDOWS DEFAULT DEVICE (follows changes)") };
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) list.Add(new(d.ID, d.FriendlyName));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { Log.Warn($"Device list: {ex.Message}"); }
        return list;
    }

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
            MMDevice? device = null;
            if (_output.DeviceId.Length > 0)
            {
                try
                {
                    var d = _enumerator.GetDevice(_output.DeviceId);
                    if (d.State == DeviceState.Active) device = d;
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException) { }
                if (device is null) Log.Warn("Chosen audio device is not available; using the Windows default device.");
            }
            device ??= _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            DeviceName = device.FriendlyName;
            _outDeviceId = _output.DeviceId.Length > 0 && device.ID == _output.DeviceId ? device.ID : null;
            var o = new WasapiOut(device, AudioClientShareMode.Shared, true, _output.BufferMs);
            o.Init(new MixerProvider(_engine.Mixer));
            o.PlaybackStopped += OnPlaybackStopped;
            o.Play();
            _out = o;
            _failures = 0;
            Status = $"PLAYING ON {DeviceName}";
            Log.Info($"Audio output opened (shared mode, {_output.BufferMs} ms) on '{DeviceName}'.");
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

    internal void Reopen(bool defaultChanged = false) => _ = ReopenAsync(defaultChanged);

    internal Task ReopenAsync(bool defaultChanged = false)
    {
        if (defaultChanged && _outDeviceId is not null) return Task.CompletedTask; // a chosen device does not follow the Windows default
        return Task.Run(async () =>
        {
            await Task.Delay(500);
            lock (_gate)
            {
                CloseOutput("REOPENING");
                if (_failures > 3) { Status = "AUDIO DEVICE FAILED REPEATEDLY — toggle audio off and on to retry"; return; }
                if (_settings.Enabled && (_session || Player.IsPlaying || DateTime.UtcNow - _lastSound < TimeSpan.FromSeconds(10))) EnsureOutput();
                else Status = "READY";
            }
        });
    }

    private void IdleCheck()
    {
        lock (_gate)
        {
            if (_out is not null && !_session && !Player.IsPlaying && _previewKey == null && _ambientTarget < 0 && ActiveVoices == 0
                && DateTime.UtcNow - _lastSound > TimeSpan.FromSeconds(10))
                CloseOutput(_settings.Enabled ? "READY — device released while idle" : "OFF");
        }
    }

    public void Dispose()
    {
        StopAudioPreview();
        _idleTimer.Dispose();
        _controlTimer.Dispose();
        _engine?.EmergencyStop();
        Player.Dispose();
        lock (_gate)
        {
            CloseOutput("OFF");
            try { if (_notifications is not null) _enumerator?.UnregisterEndpointNotificationCallback(_notifications); } catch { }
            _enumerator?.Dispose();
        }
        _auditionDeck.Unload();
        MusicDeck.Unload();
        foreach (var d in _ambientDecks) d.Unload();
        _feeder.Dispose();  // joins the feeder thread …
        _feeder.FeedNow();  // … then applies the unloads here, which closes the files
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
            if (flow == DataFlow.Render && role == Role.Multimedia) { Log.Info("Default audio device changed."); owner.Reopen(defaultChanged: true); }
        }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState)
        {
            if (deviceId == owner._outDeviceId && newState != DeviceState.Active) { Log.Info("Chosen audio device went away."); owner.Reopen(); }
        }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { if (deviceId == owner._outDeviceId) owner.Reopen(); }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
