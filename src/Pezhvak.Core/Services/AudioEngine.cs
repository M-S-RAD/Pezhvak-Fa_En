using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Pezhvak.Core.Models;

namespace Pezhvak.Core.Services;

/// <summary>
/// One audio device, one output stream and a mixing graph. Every started sound is
/// kept alive until its own last sample; a new sound is added instead of stopping
/// the previous one. This is the core fix for rapid switching and truncation.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private const int OutputSampleRate = 44100;

    // NAudio's parameterless WasapiOut constructor requests a 200 ms buffer.
    // That is a large queue of silence when the mixer is kept alive while idle,
    // so a new cue waits behind old silence instead of starting with the key.
    // Keep the shared-mode device (compatible with other applications), but ask
    // for a small buffer. Windows may round this up to the driver's period.
    private const int OutputLatencyMilliseconds = 20;

    // Internal mixing is done in small blocks, but Read fills the complete
    // request supplied by NAudio instead of returning only one block.
    private const int MixBlockBytes = 2048;

    private readonly object _gate = new();
    private readonly SoundLibrary _library;
    private readonly Action<string>? _log;
    private readonly BlockingCollection<string> _logQueue = new(new ConcurrentQueue<string>(), 1024);
    private readonly Task _logWriter;
    private int _logDropped;
    private MixedPlayback? _mixer;
    private IWavePlayer? _output;
    private Action<IWaveProvider>? _attachOutput;
    private bool _enabled;
    private bool _disposed;
    private bool _outputStopped;
    private float _volume = 1f;

    public AudioEngine(SoundLibrary library, Action<string>? log = null)
    {
        _library = library;
        _log = log;
        _logWriter = Task.Run(() =>
        {
            foreach (var line in _logQueue.GetConsumingEnumerable())
            {
                try
                {
                    _log?.Invoke(line);
                }
                catch
                {
                    // The log writer must never take the audio thread down.
                }
            }
        });
    }

    private void EnqueueLog(string message)
    {
        if (!_logQueue.TryAdd(message))
            Interlocked.Increment(ref _logDropped);
    }

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
    }

    public bool SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (enabled)
            {
                _enabled = true;

                // Initialize the mixer/output while audio is enabled, but do not
                // start a silent stream. A running idle stream leaves device-buffered
                // silence queued and makes the next cue wait behind that silence.
                // The first real cue will start the already-initialized output.
                _mixer ??= new MixedPlayback(_volume);
                _mixer.Volume = _volume;
                try
                {
                    EnsureOutputPlaying(_mixer, play: false);
                }
                catch (Exception ex)
                {
                    _log?.Invoke("آماده‌سازی خروجی صدا ناموفق بود؛ تلاش مجدد در اولین پخش: " + ex.Message);
                }

                return true;
            }

            _enabled = false;
            StopLocked();
            return true;
        }
    }

    public bool Play(SoundId id, string? reason = null, DateTime? detectedAt = null)
    {
        lock (_gate)
        {
            if (_disposed || !_enabled)
                return false;

            return PlayCore(id, reason, detectedAt);
        }
    }

    /// <summary>Preview playback works even when background detection is muted.</summary>
    public bool PlayPreview(SoundId id)
    {
        lock (_gate)
        {
            if (_disposed)
                return false;

            bool previous = _enabled;
            _enabled = true;
            try
            {
                return PlayCore(id, "preview", null);
            }
            finally
            {
                _enabled = previous;
            }
        }
    }

    public bool PlayProfile(LanguageProfile profile, string? reason = null, DateTime? detectedAt = null)
        => PlayProfile(profile, reason, detectedAt, false);

    public bool PlayProfilePreview(LanguageProfile profile)
        => PlayProfile(profile, null, null, true);

    private static void IgnoreCueLog(string _) { }

    public bool PlayShortcut(LanguageProfile profile)
        => PlayProfile(profile, "shortcut", null, false);

    public bool PlayCorrection(LanguageProfile profile)
        => PlayProfile(profile, "correction", null, true);

    public void SetVolume(int percent)
    {
        lock (_gate)
        {
            _volume = Math.Clamp(percent, 0, 100) / 100f;
            if (_mixer is not null)
                _mixer.Volume = _volume;
        }
    }

    private bool PlayProfile(LanguageProfile profile, string? reason, DateTime? detectedAt, bool force)
    {
        lock (_gate)
        {
            if (_disposed || (!force && !_enabled))
                return false;

            LoadedSound? sound = _library.ResolveProfile(profile);
            if (sound is null)
            {
                _log?.Invoke($"برای {profile.DisplayName} صدایی در دسترس نیست؛ پخش نشد.");
                return false;
            }

            try
            {
                _mixer ??= new MixedPlayback(_volume);
                _mixer.Volume = _volume;

                // Register before the output can read; the source stays alive until
                // its own end even when a different profile starts immediately.
                _mixer.AddSound(profile.DefaultSoundId ?? SoundId.English, sound, reason == "shortcut" ? IgnoreCueLog : EnqueueLog, reason, detectedAt);
                EnsureOutputPlaying(_mixer);
                if (reason == "shortcut") return true;

                _log?.Invoke(
                    $"درخواست پخش {profile.DisplayName} ({reason ?? "audio"}) در {DateTime.Now:HH:mm:ss.fff}" +
                    (detectedAt is null ? string.Empty :
                        $" — تشخیص در {detectedAt.Value:HH:mm:ss.fff}، تأخیر {(DateTime.Now - detectedAt.Value).TotalMilliseconds:F0}ms") +
                    " · موتور مختلط.");
                return true;
            }
            catch (Exception ex)
            {
                _log?.Invoke($"پخش صدا ناموفق بود ({profile.DisplayName}): {ex.Message}");
                try { _output?.Stop(); } catch { }
                try { _output?.Dispose(); } catch { }
                _output = null;
                _attachOutput = null;
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
            StopLocked();
    }

    private bool PlayCore(SoundId id, string? reason, DateTime? detectedAt)
    {
        LoadedSound? sound = _library.Resolve(id);
        if (sound is null)
        {
            _log?.Invoke($"صدای برای {id} در دسترس نیست؛ پخش نشد.");
            return false;
        }

        try
        {
            _mixer ??= new MixedPlayback(_volume);
            _mixer.Volume = _volume;

            // Register the source before the output can read from the mixer. The
            // old order let the output start against an empty mixer.
            _mixer.AddSound(id, sound, EnqueueLog, reason, detectedAt);

            EnsureOutputPlaying(_mixer);

            _log?.Invoke(
                $"درخواست پخش {id} ({reason ?? "audio"}) در {DateTime.Now:HH:mm:ss.fff}" +
                (detectedAt is null ? string.Empty :
                    $" — تشخیص در {detectedAt.Value:HH:mm:ss.fff}، تأخیر {(DateTime.Now - detectedAt.Value).TotalMilliseconds:F0}ms") +
                " · موتور مختلط.");
            return true;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"پخش صدا ناموفق بود ({id}): {ex.Message}");
            // Keep the mixer/sources: a failure creating or reusing the output
            // must not discard audio that was already accepted.
            try
            {
                _output?.Stop();
            }
            catch
            {
                // Ignore; the output is recreated on the next attempt.
            }

            try
            {
                _output?.Dispose();
            }
            catch
            {
                // Ignore.
            }

            _output = null;
            _attachOutput = null;
            return false;
        }
    }

    private void EnsureOutputPlaying(MixedPlayback mixer, bool play = true)
    {
        if (_output is null || _outputStopped)
        {
            if (_output is not null)
            {
                try
                {
                    _output.Stop();
                }
                catch
                {
                    // Ignore device errors; the output is recreated.
                }

                try
                {
                    _output.Dispose();
                }
                catch
                {
                    // Ignore.
                }
            }

            _output = null;
            _attachOutput = null;
            _output = CreateOutput(mixer);
        }

        if (!play)
            return;

        if (_output.PlaybackState != PlaybackState.Playing)
        {
            try
            {
                _output.Play();
            }
            catch
            {
                // Fall through to a clean recreation below.
            }
        }

        if (_output.PlaybackState != PlaybackState.Playing)
        {
            // A backend can report Playing while its audio thread has already
            // stopped (the NAudio EOF race). Recreate once with the same mixer;
            // the source remains in the mixer.
            try
            {
                _output.Stop();
            }
            catch
            {
                // Ignore.
            }

            try
            {
                _output.Dispose();
            }
            catch
            {
                // Ignore.
            }

            _output = null;
            _attachOutput = null;
            _output = CreateOutput(mixer);
            _output.Play();
        }
    }

    private IWavePlayer CreateOutput(IWaveProvider mixer)
    {
        WasapiOut? wasapi = null;
        try
        {
            wasapi = new WasapiOut(AudioClientShareMode.Shared, OutputLatencyMilliseconds);
            wasapi.Init(mixer);
            _attachOutput = pcm => wasapi.Init(pcm);
            wasapi.PlaybackStopped += (_, __) =>
            {
                if (ReferenceEquals(_output, wasapi))
                    _outputStopped = true;
            };
            _outputStopped = false;
            _log?.Invoke($"خروجی صدا: WASAPI (WasapiOut)، تأخیر درخواستی {OutputLatencyMilliseconds} ms.");
            return wasapi;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"دریافت خروجی WASAPI ممکن نشد ({ex.Message}); از WaveOut استفاده می‌شود.");
            if (wasapi is not null)
            {
                try
                {
                    wasapi.Dispose();
                }
                catch
                {
                    // Ignore.
                }
            }

            var wave = new WaveOutEvent
            {
                DesiredLatency = OutputLatencyMilliseconds,
                NumberOfBuffers = 2
            };
            try
            {
                wave.Init(mixer);
                _attachOutput = pcm => wave.Init(pcm);
                wave.PlaybackStopped += (_, __) =>
                {
                    if (ReferenceEquals(_output, wave))
                        _outputStopped = true;
                };
                _outputStopped = false;
                return wave;
            }
            catch
            {
                try
                {
                    wave.Dispose();
                }
                catch
                {
                    // Ignore.
                }

                throw;
            }
        }
    }

    private void StopLocked()
    {
        try
        {
            _output?.Stop();
        }
        catch
        {
            // Ignore device errors; the output is recreated if needed.
        }

        try
        {
            _output?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        _output = null;

        try
        {
            _mixer?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        _mixer = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _enabled = false;
            _disposed = true;
            StopLocked();

            _logQueue.CompleteAdding();
            try
            {
                _logWriter.Wait(1000);
            }
            catch
            {
                // Ignore a log writer that is still finishing.
            }
        }
    }

    internal static MixedPlayback CreateMixerForTest() => new MixedPlayback();

    /// <summary>
    /// Mixed PCM graph. All sources share the same 44.1 kHz/16-bit/mono format,
    /// are summed with per-sample gain limiting, and are removed only when each
    /// one reaches its natural end.
    /// </summary>
    internal sealed class MixedPlayback : IWaveProvider, IDisposable
    {
        private readonly WaveFormat _format = new(OutputSampleRate, 16, 1);
        private readonly byte[] _mixBuffer = new byte[MixBlockBytes];
        private readonly byte[] _sourceBuffer = new byte[MixBlockBytes];
        private readonly float[] _mixed = new float[MixBlockBytes / 2];
        private readonly List<ActiveSource> _sources = new();
        private readonly object _gate = new();
        private float _volume = 1f;

        public float Volume
        {
            get => _volume;
            set => _volume = Math.Clamp(value, 0f, 1f);
        }

        public MixedPlayback(float volume = 1f)
        {
            Volume = volume;
        }

        public WaveFormat WaveFormat => _format;

        public bool HasActiveSources
        {
            get { lock (_gate) return _sources.Any(s => !s.Done); }
        }

        public void AddSound(
            SoundId id,
            LoadedSound sound,
            Action<string>? log,
            string? reason = null,
            DateTime? detectedAt = null)
        {
            var source = ActiveSource.Create(id, sound, log, reason, detectedAt);
            lock (_gate)
                _sources.Add(source);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset > buffer.Length - count)
                throw new ArgumentOutOfRangeException(nameof(count));

            // PCM16 requests are even-sized. Filling the whole request is important:
            // returning only one small block can leave a large WASAPI/WaveOut buffer
            // underfilled and cause an avoidable underrun or extra device latency.
            int requested = count - (count % 2);
            if (requested == 0)
                return 0;

            lock (_gate)
            {
                int total = 0;
                while (total < requested)
                {
                    int bytes = Math.Min(requested - total, MixBlockBytes);
                    int read = ReadBlock(buffer, offset + total, bytes);
                    if (read <= 0)
                        break;

                    total += read;
                }

                return total;
            }
        }

        private int ReadBlock(byte[] buffer, int offset, int bytes)
        {
            int samples = bytes / 2;
            if (samples <= 0)
                return 0;

            // A live output must never see 0 as "end of stream". Return real
            // silence while idle so the device keeps its stream/state.
            if (_sources.Count == 0)
            {
                Array.Clear(buffer, offset, bytes);
                return bytes;
            }

            Array.Clear(_mixed, 0, samples);
            int active = 0;

            for (int i = 0; i < _sources.Count; i++)
            {
                ActiveSource source = _sources[i];
                int n = source.Read(_sourceBuffer, 0, bytes);
                if (n <= 0)
                    continue;

                active++;
                for (int j = 0; j < n / 2; j++)
                    _mixed[j] += BinaryPrimitives.ReadInt16LittleEndian(_sourceBuffer.AsSpan(j * 2)) / 32768f;
            }

            // Remove only sources that reached EOF. An active source is never
            // dropped because another sound started.
            for (int i = _sources.Count - 1; i >= 0; i--)
            {
                if (_sources[i].Done)
                {
                    _sources[i].Dispose();
                    _sources.RemoveAt(i);
                }
            }

            if (active == 0)
            {
                // Keep the output stream alive with real silence instead of
                // signalling end-of-stream.
                Array.Clear(buffer, offset, bytes);
                return bytes;
            }

            // Float mixing with peak normalization avoids hard clipping while
            // overlapping sounds are mixed. The final conversion is 16-bit.
            float peak = 0f;
            for (int j = 0; j < samples; j++)
            {
                float absolute = MathF.Abs(_mixed[j]);
                if (absolute > peak)
                    peak = absolute;
            }

            float gain = peak > 1f ? 1f / peak : 1f;
            for (int j = 0; j < samples; j++)
            {
                float value = Math.Min(1f, Math.Max(-1f, _mixed[j] * gain)) * _volume;
                short sample = (short)MathF.Round(value * 32767f);
                BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(offset + j * 2), sample);
            }

            return bytes;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                foreach (ActiveSource source in _sources)
                    source.Dispose();

                _sources.Clear();
            }
        }
    }

    private sealed class ActiveSource : IDisposable
    {
        private const int ChunkSize = 8192;

        private readonly byte[] _chunk = new byte[ChunkSize];
        private readonly IWaveProvider _pcm;
        private readonly WaveStream? _reader;
        private readonly SoundId _id;
        private readonly double _expectedSeconds;
        private readonly Action<string>? _log;
        private readonly string? _reason;
        private readonly DateTime? _detectedAt;
        private bool _started;

        private long _frames;
        private bool _eof;
        private bool _done;
        private bool _logged;
        private bool _disposed;

        private ActiveSource(
            SoundId id,
            double expectedSeconds,
            IWaveProvider pcm,
            WaveStream? reader,
            Action<string>? log,
            string? reason,
            DateTime? detectedAt)
        {
            _id = id;
            _expectedSeconds = expectedSeconds;
            _pcm = pcm;
            _reader = reader;
            _log = log;
            _reason = reason;
            _detectedAt = detectedAt;
        }

        public bool Done => _done;

        public static ActiveSource Create(
            SoundId id,
            LoadedSound sound,
            Action<string>? log,
            string? reason = null,
            DateTime? detectedAt = null)
        {
            // The common path uses PCM decoded once at load time; no source-format
            // parsing or resampling happens when a language change requests playback.
            if (sound.Pcm16 is { Length: > 0 } && sound.PlaybackFormat is { } playbackFormat)
            {
                var pcmProvider = new PcmWaveProvider(sound.Pcm16, playbackFormat);
                return new ActiveSource(id, sound.DurationSeconds, pcmProvider, null, log, reason, detectedAt);
            }

            // Fallback for callers/tests that supply only encoded source bytes. Normal
            // imports always take the Pcm16 path above; this path also understands
            // non-WAV AudioFileReader instances without assuming a WAV container.
            var reader = sound.OpenReader();
            WaveFormat original = reader.WaveFormat;

            if (original.Channels is < 1 or > 2)
            {
                reader.Dispose();
                throw new NotSupportedException("فایل صوتی باید mono یا استریو باشد.");
            }

            ISampleProvider input = reader is ISampleProvider sampleProvider
                ? sampleProvider
                : reader.ToSampleProvider();
            if (original.Channels == 2)
                input = new StereoToMonoSampleProvider(input);

            if (original.SampleRate != OutputSampleRate)
                input = new WdlResamplingSampleProvider(input, OutputSampleRate);

            var pcm = new SampleToWaveProvider16(input);
            return new ActiveSource(id, sound.DurationSeconds, pcm, reader, log, reason, detectedAt);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            if (_done || count <= 0)
                return 0;

            // Stream directly from the PCM provider. The previous ring copied
            // through a stale read index and could overwrite unread samples;
            // a single producer/consumer stream does not need that buffering.
            int copied = 0;
            while (copied < count && !_eof)
            {
                int want = Math.Min(ChunkSize, count - copied);
                int n = _pcm.Read(_chunk, 0, want);
                if (n <= 0)
                {
                    _eof = true;
                    break;
                }

                Buffer.BlockCopy(_chunk, 0, buffer, offset + copied, n);
                copied += n;
            }

            if (copied == 0 && _eof)
            {
                _done = true;
                LogComplete();
                return 0;
            }

            if (copied > 0)
            {
                _frames += copied / 2;
                if (!_started)
                {
                    _started = true;
                    var now = DateTime.Now;
                    _log?.Invoke(
                        $"پخش {_id} ({_reason ?? "audio"}) شروع شد در {now:HH:mm:ss.fff}" +
                        (_detectedAt is null ? string.Empty :
                            $" — تشخیص در {_detectedAt.Value:HH:mm:ss.fff}، تأخیر {(now - _detectedAt.Value).TotalMilliseconds:F0}ms"));
                }
            }

            if (_eof)
            {
                _done = true;
                LogComplete();
            }

            return copied;
        }

        private void LogComplete()
        {
            if (_logged)
                return;

            _logged = true;
            double actual = _frames / (double)OutputSampleRate;
            double difference = Math.Abs(actual - _expectedSeconds);

            if (difference <= 0.20)
                _log?.Invoke($"پخش {_id} ({_reason ?? "audio"}) کامل شد ({actual:F2}s / {_expectedSeconds:F2}s).");
            else
                _log?.Invoke($"هشدار: پخش {_id} ({_reason ?? "audio"}) {actual:F2}s به‌انجام رسید (پیش‌بینی {_expectedSeconds:F2}s).");
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            try
            {
                _reader?.Dispose();
            }
            catch
            {
                // Ignore.
            }
        }
    }

    private sealed class PcmWaveProvider : IWaveProvider
    {
        private readonly byte[] _pcm;
        private int _position;

        public PcmWaveProvider(byte[] pcm, WaveFormat format)
        {
            _pcm = pcm;
            WaveFormat = format;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(byte[] buffer, int offset, int count)
        {
            int remaining = _pcm.Length - _position;
            int n = Math.Min(count, remaining);
            if (n <= 0)
                return 0;

            Buffer.BlockCopy(_pcm, _position, buffer, offset, n);
            _position += n;
            return n;
        }
    }
}