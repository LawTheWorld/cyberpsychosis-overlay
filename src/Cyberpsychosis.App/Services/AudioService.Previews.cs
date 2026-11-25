using System.IO;
using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.App.Services;

public sealed partial class AudioService
{
    private sealed class MusicInput(AudioService owner) : IStereoInput
    {
        public void ReadFrame(out float left, out float right)
        {
            if (!owner._auditioning)
            {
                if (owner.Player.IsPlaying) owner.MusicDeck.ReadFrame(out left, out right);
                else left = right = 0;
                return;
            }
            if (owner.Player.IsPlaying) owner.MusicDeck.ReadFrame(out _, out _);
            owner._auditionDeck.ReadFrame(out left, out right);
        }
    }

    private volatile bool _auditioning;
    private volatile string? _previewKey;
    private long _previewGeneration;
    private double _previewStart, _previewEnd;
    private int _previewVoice;
    private DistortionKind? _previewProcessor;
    private bool _previewTakeover;
    private string _previewStatus = "";
    public string? PreviewKey => _previewKey;
    public string PreviewStatus { get { lock (_gate) return _previewStatus; } }
    public double PreviewProgress
    {
        get { lock (_gate) return _previewKey == null || _previewEnd <= _previewStart ? 0 :
            Math.Clamp((_clock.Now - _previewStart) / (_previewEnd - _previewStart), 0, 1); }
    }

    public void StopAudioPreview()
    {
        lock (_gate)
        {
            _previewGeneration++;
            if (_previewVoice != 0) _engine?.StopLoop(_previewVoice, 15);
            if (_previewProcessor is { } kind) Coordinator.StopProcessorPreview(kind);
            if (_previewTakeover && Coordinator.ManualPreviewActive) Coordinator.CancelTakeover();
            if (_auditioning) { _auditioning = false; _auditionDeck.Unload(); MusicFx.ResetStream(); }
            if (_previewBand >= 0 && !_session) Ambient.SetTarget(-1, 0.025f, CrossfadeCurve.Linear);
            _previewBand = -1;
            _previewTakeover = false;
            _previewProcessor = null;
            _previewVoice = 0;
            _previewKey = null;
            _previewStatus = "";
        }
    }

    private bool BeginPreview(string key)
    {
        var same = _previewKey == key;
        StopAudioPreview();
        if (same) return false;
        if (!_settings.Enabled || _settings.Mode == AudioMode.Muted || _paused)
        {
            _previewStatus = "Enable audio and resume playback to preview.";
            return false;
        }
        EnsureOutput();
        if (_out == null) { _previewStatus = Status; return false; }
        _previewKey = key;
        _previewStart = _clock.Now;
        _previewEnd = double.PositiveInfinity;
        _lastSound = DateTime.UtcNow;
        return true;
    }

    public async Task PreviewCandidate(string effectId, string path)
    {
        long generation;
        lock (_gate)
        {
            if (!BeginPreview("candidate/" + effectId)) return;
            generation = _previewGeneration;
        }
        try
        {
            var pcm = await Task.Run(() => AudioLibrary.Decode(path, out _));
            lock (_gate)
            {
                if (generation != _previewGeneration) return;
                var voice = _engine?.PreviewSample(pcm, effectId) ?? default;
                _previewVoice = voice.Handle;
                _previewEnd = _clock.Now + voice.Seconds;
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (generation != _previewGeneration) return;
                StopAudioPreview();
                _previewStatus = ex.Message;
            }
        }
    }

    private void PollPreview()
    {
        if (_previewKey == null) return;
        lock (_gate)
        {
            if (_clock.Now >= _previewEnd || (_auditioning && (_auditionDeck.Ended || _auditionDeck.Error != null))
                || (_previewTakeover && !Coordinator.ManualPreviewActive)) StopAudioPreview();
        }
    }

    public void PreviewCue(string id, string key, string? effectId = null)
    {
        lock (_gate)
        {
            if (!BeginPreview(key)) return;
            var voice = _engine?.PreviewCue(id, effectId) ?? default;
            _previewVoice = voice.Handle;
            _previewEnd = _clock.Now + voice.Seconds;
            if (_previewVoice == 0) { StopAudioPreview(); _previewStatus = "Sound unavailable."; }
        }
    }

    public string PreviewAmbient(int band)
    {
        lock (_gate)
        {
            if (!BeginPreview($"band/{band}")) return _previewStatus;
            if (TrackPath(band) == null) { StopAudioPreview(); return _previewStatus = "No approved soundtrack for this band."; }
            _previewBand = band;
            _previewEnd = _clock.Now + 60;
            return "";
        }
    }

    public void StopAmbientPreview() => StopAudioPreview();

    public string PreviewTakeover(TakeoverStyle? style = null, bool breakdown = false)
    {
        var song = Player.Current?.Path;
        lock (_gate)
        {
            var key = breakdown ? "breakdown" : "takeover";
            if (!BeginPreview(key)) return _previewStatus;
            if (_settings.Mode != AudioMode.Hybrid) { StopAudioPreview(); return _previewStatus = "Select Hybrid to preview both layers."; }
            void Start()
            {
                Coordinator.MusicPlaying = _auditioning || Player.IsPlaying;
                if (!_session) _previewBand = 0;
                var message = Coordinator.PreviewTakeover(style, breakdown ? "breakdown" : null);
                _previewTakeover = Coordinator.ManualPreviewActive;
                if (!_previewTakeover) { StopAudioPreview(); _previewStatus = message; return; }
                _previewStart = _clock.Now;
                _previewEnd = _previewStart + Coordinator.TakeoverDuration;
            }
            if (Player.IsPlaying) Start(); else OpenAudition(song, Start);
            return _previewStatus;
        }
    }

    public string PreviewDistortion(DistortionKind kind)
    {
        var song = Player.Current?.Path;
        lock (_gate)
        {
            if (!BeginPreview($"processor/{kind}")) return _previewStatus;
            void Start()
            {
                _previewProcessor = kind;
                _previewStart = _clock.Now;
                _previewEnd = _previewStart + Coordinator.Preview(kind);
            }
            if (Player.IsPlaying || _ambientTarget >= 0) Start(); else OpenAudition(song, Start);
            return _previewStatus;
        }
    }

    public void PreviewSong(string? path, string key = "song")
    {
        lock (_gate)
        {
            if (BeginPreview(key)) OpenAudition(path, () =>
            {
                _previewStart = _clock.Now;
                _previewEnd = _previewStart + 30;
            });
        }
    }

    private void OpenAudition(string? path, Action onReady)
    {
        if (!File.Exists(path)) { StopAudioPreview(); _previewStatus = "Select an available local song first."; return; }
        var generation = _previewGeneration;
        _previewStatus = "Opening song…";
        Task.Run(() =>
        {
            try
            {
                var decoder = new FileAudioDecoder(path);
                lock (_gate)
                {
                    if (generation != _previewGeneration) { decoder.Dispose(); return; }
                    _auditionDeck.Load(decoder, loop: false);
                    MusicFx.ResetStream();
                    _auditioning = true;
                    _feeder.Wake();
                    _previewStatus = "";
                    onReady();
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (generation != _previewGeneration) return;
                    StopAudioPreview();
                    _previewStatus = $"Could not preview song: {ex.Message}";
                }
            }
        });
    }
}
