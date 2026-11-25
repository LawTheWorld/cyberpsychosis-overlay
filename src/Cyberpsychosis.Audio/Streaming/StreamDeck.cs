using System.Collections.Concurrent;

namespace Cyberpsychosis.Audio.Streaming;

/// <summary>
/// A decoder that produces interleaved stereo float samples at <see cref="AudioFormat.SampleRate"/>. Only ever called
/// from the <see cref="StreamFeeder"/> thread (never from the audio callback), so it may block on file IO.
/// </summary>
public interface IAudioDecoder : IDisposable
{
    /// <summary>Fills up to <paramref name="count"/> floats (an even number); 0 = end of stream.</summary>
    int Read(float[] buffer, int offset, int count);
    double LengthSeconds { get; }
    void Seek(double seconds);
}

/// <summary>
/// Single-producer / single-consumer stereo ring buffer. The feeder thread writes, the audio thread reads; no locks,
/// no allocation after construction.
/// </summary>
public sealed class StereoRing
{
    private readonly float[] _data;
    private readonly int _frames;
    private long _write; // frames written (producer)
    private long _read;  // frames read (consumer)

    public StereoRing(int frames)
    {
        _frames = frames;
        _data = new float[frames * 2];
    }

    public int CapacityFrames => _frames;
    public int AvailableToRead => (int)(Volatile.Read(ref _write) - Volatile.Read(ref _read));
    public int AvailableToWrite => _frames - AvailableToRead;

    /// <summary>Producer: copies interleaved frames in. Returns frames written.</summary>
    public int Write(float[] src, int frames)
    {
        var n = Math.Min(frames, AvailableToWrite);
        var w = Volatile.Read(ref _write);
        for (var i = 0; i < n; i++)
        {
            var idx = (int)((w + i) % _frames) * 2;
            _data[idx] = src[2 * i];
            _data[idx + 1] = src[2 * i + 1];
        }
        Volatile.Write(ref _write, w + n);
        return n;
    }

    /// <summary>Consumer: reads one frame. Returns false on underrun.</summary>
    public bool ReadFrame(out float l, out float r)
    {
        var rd = Volatile.Read(ref _read);
        if (Volatile.Read(ref _write) - rd <= 0) { l = r = 0; return false; }
        var idx = (int)(rd % _frames) * 2;
        l = _data[idx];
        r = _data[idx + 1];
        Volatile.Write(ref _read, rd + 1);
        return true;
    }

    /// <summary>Consumer: discards everything currently buffered.</summary>
    public void DiscardAll() => Volatile.Write(ref _read, Volatile.Read(ref _write));
}

/// <summary>
/// A streamed stereo track: decoder (feeder thread) → ring (≈1 s) → audio thread. Load/seek/unload are requests that
/// the feeder applies; the audio thread acknowledges flushes, so stale audio never plays after a seek or track change.
/// Position is counted in frames actually delivered to the audio thread.
/// </summary>
public sealed class StreamDeck : Processing.IStereoInput
{
    private enum Op { Load, Seek, Unload }
    private readonly record struct Request(Op Op, IAudioDecoder? Decoder = null, double Seconds = 0, bool Loop = false);

    private readonly StereoRing _ring;
    private readonly ConcurrentQueue<Request> _requests = new();
    private IAudioDecoder? _decoder;    // feeder thread only
    private volatile bool _loop;
    private volatile bool _eof;
    private volatile bool _hasTrack;
    private volatile int _flushRequested, _flushAcknowledged;
    private long _framesSinceFlush;     // audio thread writes, any thread reads
    private double _basePosition;       // position of the first frame after the last flush
    private double _pendingBase;
    private double _length;
    private volatile string? _error;
    private long _underruns;

    public StreamDeck(string name, int bufferFrames = AudioFormat.SampleRate)
    {
        Name = name;
        _ring = new StereoRing(bufferFrames);
    }

    public string Name { get; }
    public bool HasTrack => _hasTrack;
    public bool Loop { get => _loop; set => _loop = value; }
    /// <summary>True once the decoder reached its end (non-looping) and every buffered frame was played.</summary>
    public bool Ended => _hasTrack && _eof && !_loop && _ring.AvailableToRead == 0 && _flushRequested == _flushAcknowledged;
    public double LengthSeconds => Volatile.Read(ref _length);
    public double PositionSeconds
    {
        get
        {
            var p = Volatile.Read(ref _basePosition) + Interlocked.Read(ref _framesSinceFlush) / (double)AudioFormat.SampleRate;
            var len = LengthSeconds;
            return len > 0 && _loop ? p % len : len > 0 ? Math.Min(p, len) : p;
        }
    }
    public string? Error => _error;
    public long Underruns => Interlocked.Read(ref _underruns);
    public int BufferedFrames => _ring.AvailableToRead;

    // ------------------------------------------------------------------ control thread

    /// <summary>Plays <paramref name="decoder"/> from <paramref name="startSeconds"/>; the deck takes ownership.</summary>
    public void Load(IAudioDecoder decoder, bool loop, double startSeconds = 0)
    {
        _hasTrack = true;
        _eof = false;
        _error = null;
        _requests.Enqueue(new Request(Op.Load, decoder, Math.Max(0, startSeconds), loop));
    }

    public void Seek(double seconds) { if (_hasTrack) _requests.Enqueue(new Request(Op.Seek, Seconds: Math.Max(0, seconds))); }

    public void Unload()
    {
        _hasTrack = false;
        _requests.Enqueue(new Request(Op.Unload));
    }

    // ------------------------------------------------------------------ feeder thread

    private readonly float[] _scratch = new float[4096 * 2];

    /// <summary>Feeder thread: applies requests and tops up the ring. Returns true if it did any work.</summary>
    internal bool Feed()
    {
        var worked = false;
        while (_requests.TryDequeue(out var r))
        {
            worked = true;
            switch (r.Op)
            {
                case Op.Load:
                    SafeDispose(_decoder);
                    _decoder = r.Decoder;
                    _loop = r.Loop;
                    _eof = false;
                    try
                    {
                        Volatile.Write(ref _length, _decoder?.LengthSeconds ?? 0);
                        if (r.Seconds > 0) _decoder?.Seek(r.Seconds);
                    }
                    catch (Exception ex) { Fail(ex); }
                    RequestFlush(r.Seconds);
                    break;
                case Op.Seek:
                    if (_decoder is null) break;
                    try { _decoder.Seek(r.Seconds); _eof = false; } catch (Exception ex) { Fail(ex); }
                    RequestFlush(r.Seconds);
                    break;
                case Op.Unload:
                    SafeDispose(_decoder);
                    _decoder = null;
                    _eof = true;
                    RequestFlush(0);
                    break;
            }
        }
        if (_decoder is null || _flushRequested != _flushAcknowledged) return worked; // wait for the audio thread to drop stale frames
        var space = _ring.AvailableToWrite;
        var guard = 0;
        while (space >= 1024 && !_eof && guard++ < 8)
        {
            var want = Math.Min(space, _scratch.Length / 2) * 2;
            int got;
            try { got = _decoder.Read(_scratch, 0, want); }
            catch (Exception ex) { Fail(ex); break; }
            if (got <= 0)
            {
                if (_loop && _length > 0.05)
                {
                    try { _decoder.Seek(0); } catch (Exception ex) { Fail(ex); break; }
                    continue;
                }
                _eof = true;
                break;
            }
            _ring.Write(_scratch, got / 2);
            space = _ring.AvailableToWrite;
            worked = true;
        }
        return worked;
    }

    private void RequestFlush(double basePosition)
    {
        Volatile.Write(ref _pendingBase, basePosition);
        Interlocked.Increment(ref _flushRequested);
    }

    private void Fail(Exception ex)
    {
        _error = ex.Message;
        _eof = true;
        SafeDispose(_decoder);
        _decoder = null;
    }

    private static void SafeDispose(IAudioDecoder? d) { try { d?.Dispose(); } catch { /* decoder teardown must not kill the feeder */ } }

    // ------------------------------------------------------------------ audio thread

    /// <summary>Audio thread: one frame (silence on underrun or while no track is loaded).</summary>
    public void ReadFrame(out float l, out float r)
    {
        var req = _flushRequested;
        if (req != _flushAcknowledged)
        {
            _ring.DiscardAll();
            Volatile.Write(ref _basePosition, Volatile.Read(ref _pendingBase));
            Interlocked.Exchange(ref _framesSinceFlush, 0);
            _flushAcknowledged = req;
        }
        if (_ring.ReadFrame(out l, out r)) { Interlocked.Increment(ref _framesSinceFlush); return; }
        if (_hasTrack && !_eof) Interlocked.Increment(ref _underruns);
    }

    /// <summary>Emergency silence (audio thread): drops buffered audio immediately.</summary>
    public void DropBuffered() => _ring.DiscardAll();
}

/// <summary>
/// One background thread that keeps every registered <see cref="StreamDeck"/> topped up (~every 8 ms). File IO and
/// decoding happen here, never on the audio callback or the UI thread.
/// </summary>
public sealed class StreamFeeder : IDisposable
{
    private readonly List<StreamDeck> _decks = new();
    private readonly object _gate = new();
    private readonly Thread? _thread;
    private readonly AutoResetEvent _wake = new(false);
    private volatile bool _stop;

    /// <param name="background">False = no thread; the caller drives <see cref="FeedNow"/> (tests and offline tools).</param>
    public StreamFeeder(bool background = true)
    {
        if (!background) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "CYBERPSYCHOSIS audio feeder", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Register(StreamDeck deck) { lock (_gate) _decks.Add(deck); _wake.Set(); }
    public void Wake() => _wake.Set();

    private void Run()
    {
        var local = new List<StreamDeck>();
        while (!_stop)
        {
            lock (_gate) { local.Clear(); local.AddRange(_decks); }
            foreach (var d in local)
            {
                try { d.Feed(); }
                catch (Exception) { /* a broken decoder is reported through the deck; keep feeding the others */ }
            }
            _wake.WaitOne(8);
        }
    }

    /// <summary>Synchronously feeds every deck once (tests and tools).</summary>
    public void FeedNow()
    {
        List<StreamDeck> local;
        lock (_gate) local = _decks.ToList();
        foreach (var d in local) d.Feed();
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread?.Join(500);
        _wake.Dispose();
    }
}
