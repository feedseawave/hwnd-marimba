using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace HwndMarimba;

public sealed unsafe class MarimbaSynth : IDisposable
{
    public const int SampleRate = 44100;
    public const int Channels = 2;
    private const int BufferFrames = 512; // ~11.6ms per buffer
    private const int BufferCount = 4;
    private const int MaxVoices = 32;
    private const int MaxScheduledNotes = 48;

    private struct Voice
    {
        public bool Active;
        public IntPtr OwnerHwnd;
        public TimbreKind Timbre;
        public float PitchRatio; // Multiplier over owner window's fundamental (e.g. 1.5 for 5th)
        public float CurrentFreq;
        public float TargetFreq;
        public float Velocity;
        public float Pan; // -1..+1
        public float Age; // seconds
        public float MaxDuration;
        public float Phase1;
        public float Phase2;
        public float Phase3;
        public float FilterLow;
        public float FilterBand;
        public uint NoiseSeed;
    }

    private struct SlideResonator
    {
        public bool Active;
        public IntPtr Hwnd;
        public TimbreKind Timbre;
        public uint LastSeenEpoch;
        public float CurrentFreq;
        public float TargetFreq;
        public float CurrentGain;
        public float TargetGain;
        public float Pan;
        public float Phase1;
        public float Phase2;
        public float VibratoPhase;
        public float IdleTimer;
    }

    private struct ScheduledNote
    {
        public bool Active;
        public float DelaySec;
        public IntPtr OwnerHwnd;
        public TimbreKind Timbre;
        public float PitchRatio;
        public float FreqHz;
        public float Velocity;
        public float Pan;
    }

    private sealed class WaveBuffer
    {
        public short[] Samples = new short[BufferFrames * Channels];
        public GCHandle SamplesHandle;
        public GCHandle HeaderHandle;
        public bool Prepared;
    }

    private sealed class WavRecorder : IDisposable
    {
        private readonly string _path;
        private readonly object _enqueueLock = new();
        private readonly BlockingCollection<byte[]> _queue = new(boundedCapacity: 256);
        private readonly Thread _writerThread;
        private long _dataBytes;
        private bool _stopped;
        private bool _disposed;
        private long _startTick;

        public string FilePath => _path;
        public double ElapsedSeconds => (Environment.TickCount64 - _startTick) / 1000.0;
        public bool HadError { get; private set; }

        public WavRecorder(string path)
        {
            _path = path;
            _startTick = Environment.TickCount64;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            _writerThread = new Thread(WriteLoop)
            {
                Name = "HwndMarimba.WavRecorder",
                IsBackground = true
            };
            _writerThread.Start();
        }

        public void Enqueue(ReadOnlySpan<short> pcmInterleaved, int frameCount)
        {
            if (frameCount <= 0) return;
            int byteCount = frameCount * Channels * sizeof(short);
            byte[] chunk = new byte[byteCount];
            MemoryMarshal.AsBytes(pcmInterleaved[..(frameCount * Channels)]).CopyTo(chunk);

            // Serialize TryAdd against StopAndFinish/CompleteAdding so the audio thread never hits InvalidOperationException/ObjectDisposedException
            lock (_enqueueLock)
            {
                if (_stopped || _disposed) return;
                _queue.TryAdd(chunk); // Drop rather than block the real-time audio thread
            }
        }

        private void WriteLoop()
        {
            try
            {
                using var fs = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read, 32768);
                WriteWavHeader(fs, 0);
                foreach (byte[] chunk in _queue.GetConsumingEnumerable())
                {
                    fs.Write(chunk, 0, chunk.Length);
                    _dataBytes += chunk.Length;
                }
                fs.Seek(0, SeekOrigin.Begin);
                WriteWavHeader(fs, (uint)Math.Min(_dataBytes, uint.MaxValue - 44));
                fs.Flush();
            }
            catch
            {
                HadError = true;
            }
        }

        private static void WriteWavHeader(Stream s, uint dataBytes)
        {
            using var bw = new BinaryWriter(s, System.Text.Encoding.ASCII, leaveOpen: true);
            bw.Write("RIFF"u8);
            bw.Write(36u + dataBytes);
            bw.Write("WAVE"u8);
            bw.Write("fmt "u8);
            bw.Write(16u); // PCM chunk size
            bw.Write((ushort)1); // IEEE/PCM = 1
            bw.Write((ushort)Channels);
            bw.Write((uint)SampleRate);
            bw.Write((uint)(SampleRate * Channels * sizeof(short)));
            bw.Write((ushort)(Channels * sizeof(short)));
            bw.Write((ushort)16);
            bw.Write("data"u8);
            bw.Write(dataBytes);
        }

        public string StopAndFinish()
        {
            bool shouldJoin = false;
            lock (_enqueueLock)
            {
                if (!_stopped)
                {
                    _stopped = true;
                    _queue.CompleteAdding();
                    shouldJoin = true;
                }
            }
            if (shouldJoin)
                _writerThread.Join(2000);
            return _path;
        }

        public void Dispose()
        {
            StopAndFinish();
            lock (_enqueueLock)
            {
                if (_disposed) return;
                _disposed = true;
                _queue.Dispose();
            }
        }
    }

    private readonly bool _offlineMode;
    private readonly object _voiceLock = new();
    private readonly Voice[] _voices = new Voice[MaxVoices];
    private readonly SlideResonator[] _slides = new SlideResonator[16];
    private readonly ScheduledNote[] _scheduled = new ScheduledNote[MaxScheduledNotes];

    // Stereo Schroeder reverb buffers (pre-allocated, zero GC)
    private readonly float[] _combL1 = new float[1327];
    private readonly float[] _combR1 = new float[1361];
    private readonly float[] _combL2 = new float[1559];
    private readonly float[] _combR2 = new float[1597];
    private readonly float[] _combL3 = new float[1787];
    private readonly float[] _combR3 = new float[1823];
    private readonly float[] _combL4 = new float[1999];
    private readonly float[] _combR4 = new float[2027];
    private readonly float[] _allpassL = new float[347];
    private readonly float[] _allpassR = new float[373];
    // Warm damped stereo ping-pong ambient delay (333ms L / 500ms R at 44.1kHz)
    private readonly float[] _delayL = new float[14700];
    private readonly float[] _delayR = new float[22050];
    private int _dIdxL, _dIdxR;
    private float _dLpL, _dLpR;
    private int _cIdxL1, _cIdxR1, _cIdxL2, _cIdxR2, _cIdxL3, _cIdxR3, _cIdxL4, _cIdxR4, _apIdxL, _apIdxR;
    private float _combStoreL1, _combStoreR1, _combStoreL2, _combStoreR2, _combStoreL3, _combStoreR3, _combStoreL4, _combStoreR4;

    private readonly object _waveIoLock = new();
    private IntPtr _hWaveOut = IntPtr.Zero;
    private AutoResetEvent? _waveEvent;
    private WaveBuffer[]? _waveBuffers;
    private Thread? _audioThread;
    private int _disposed;
    private bool _running;
    private volatile bool _muted;
    private volatile bool _timerPeriodSet;
    private volatile float _masterVolume = 0.82f;
    private volatile float _reverbMix = 0.36f;
    private float _currentMaster = 0.80f;
    private int _nextVoiceCursor;
    private uint _pitchEpoch;
    private long _totalRenderedFrames;
    private int _totalTriggeredNotes;
    private float _meterL;
    private float _meterR;
    private WavRecorder? _recorder;

    public bool IsMuted
    {
        get => _muted;
        set => _muted = value;
    }

    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = Math.Clamp(value, 0f, 1.0f);
    }

    public float ReverbMix
    {
        get => _reverbMix;
        set => _reverbMix = Math.Clamp(value, 0f, 0.75f);
    }

    public bool AudioDeviceOpen => _hWaveOut != IntPtr.Zero;
    public bool IsRecording => _recorder != null;
    public double RecordingElapsedSeconds => _recorder?.ElapsedSeconds ?? 0.0;
    public long TotalRenderedFrames => Interlocked.Read(ref _totalRenderedFrames);
    public int TotalTriggeredNotes => Volatile.Read(ref _totalTriggeredNotes);

    public MarimbaSynth(bool offlineMode = false)
    {
        _offlineMode = offlineMode;
        _currentMaster = _masterVolume;
        if (!_offlineMode)
        {
            TryStartWaveOut();
        }
    }

    public void GetOutputLevels(out float left, out float right)
    {
        left = Volatile.Read(ref _meterL);
        right = Volatile.Read(ref _meterR);
    }

    public int GetActiveSlideCount()
    {
        lock (_voiceLock)
        {
            int count = 0;
            for (int i = 0; i < _slides.Length; i++)
                if (_slides[i].Active) count++;
            return count;
        }
    }

    public float[] SnapshotActiveVoiceTargetFrequencies()
    {
        lock (_voiceLock)
        {
            var list = new List<float>(MaxVoices);
            for (int i = 0; i < MaxVoices; i++)
                if (_voices[i].Active) list.Add(_voices[i].TargetFreq);
            return list.ToArray();
        }
    }

    public bool StartRecording(string outputPath)
    {
        if (Volatile.Read(ref _disposed) != 0) return false;
        lock (_voiceLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _recorder != null) return false;
            try
            {
                _recorder = new WavRecorder(outputPath);
                return true;
            }
            catch
            {
                _recorder = null;
                return false;
            }
        }
    }

    public string? StopRecording()
    {
        WavRecorder? rec;
        lock (_voiceLock)
        {
            rec = _recorder;
            _recorder = null;
        }
        if (rec == null) return null;
        string path = rec.StopAndFinish();
        bool err = rec.HadError;
        rec.Dispose();
        return err ? null : path;
    }

    private void TryStartWaveOut()
    {
        var fmt = new NativeMethods.WAVEFORMATEX
        {
            wFormatTag = NativeMethods.WAVE_FORMAT_PCM,
            nChannels = Channels,
            nSamplesPerSec = SampleRate,
            wBitsPerSample = 16,
            nBlockAlign = Channels * sizeof(short),
            nAvgBytesPerSec = SampleRate * Channels * sizeof(short),
            cbSize = 0
        };

        _waveEvent = new AutoResetEvent(false);
        IntPtr eventHandle = _waveEvent.SafeWaitHandle.DangerousGetHandle();

        int hr = NativeMethods.waveOutOpen(out _hWaveOut, -1, ref fmt, eventHandle, IntPtr.Zero, NativeMethods.CALLBACK_EVENT);
        if (hr != 0 || _hWaveOut == IntPtr.Zero)
        {
            _hWaveOut = IntPtr.Zero;
            _waveEvent.Dispose();
            _waveEvent = null;
            return;
        }

        if (NativeMethods.timeBeginPeriod(1) == 0)
            _timerPeriodSet = true;

        _waveBuffers = new WaveBuffer[BufferCount];
        int hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();

        for (int i = 0; i < BufferCount; i++)
        {
            var wb = new WaveBuffer();
            wb.SamplesHandle = GCHandle.Alloc(wb.Samples, GCHandleType.Pinned);

            var hdr = new NativeMethods.WAVEHDR
            {
                lpData = wb.SamplesHandle.AddrOfPinnedObject(),
                dwBufferLength = (uint)(wb.Samples.Length * sizeof(short)),
                dwFlags = 0
            };
            wb.HeaderHandle = GCHandle.Alloc(hdr, GCHandleType.Pinned);

            IntPtr hdrPtr = wb.HeaderHandle.AddrOfPinnedObject();
            if (NativeMethods.waveOutPrepareHeader(_hWaveOut, hdrPtr, hdrSize) == 0)
            {
                wb.Prepared = true;
                NativeMethods.waveOutWrite(_hWaveOut, hdrPtr, hdrSize);
            }

            _waveBuffers[i] = wb;
        }

        Volatile.Write(ref _running, true);
        _audioThread = new Thread(AudioFeedLoop)
        {
            Name = "HwndMarimba.WaveOutEngine",
            IsBackground = true,
            Priority = ThreadPriority.Highest
        };
        _audioThread.Start();
    }

    private void AudioFeedLoop()
    {
        WaveBuffer[]? buffers = _waveBuffers;
        AutoResetEvent? waveEvent = _waveEvent;
        if (buffers == null || waveEvent == null)
            return;

        int hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();

        while (Volatile.Read(ref _running))
        {
            bool wroteAny = false;
            for (int i = 0; i < buffers.Length; i++)
            {
                if (!Volatile.Read(ref _running))
                    return;

                WaveBuffer wb = buffers[i];
                if (!wb.Prepared)
                    continue;

                var hdrPtr = (NativeMethods.WAVEHDR*)wb.HeaderHandle.AddrOfPinnedObject();
                uint flags = Volatile.Read(ref hdrPtr->dwFlags);
                if ((flags & NativeMethods.WHDR_DONE) != 0)
                {
                    RenderStereoPcm16(wb.Samples, BufferFrames);
                    lock (_waveIoLock)
                    {
                        if (!Volatile.Read(ref _running) || _hWaveOut == IntPtr.Zero)
                            return;
                        NativeMethods.waveOutWrite(_hWaveOut, (IntPtr)hdrPtr, hdrSize);
                    }
                    wroteAny = true;
                }
            }

            if (!wroteAny && Volatile.Read(ref _running))
            {
                try
                {
                    waveEvent.WaitOne(20);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Advances the pitch-update epoch and fades out any SlideResonator whose window disappeared or minimized.
    /// </summary>
    public void BeginPitchFrame()
    {
        lock (_voiceLock)
        {
            _pitchEpoch++;
            for (int i = 0; i < _slides.Length; i++)
            {
                if (_slides[i].Active && unchecked(_pitchEpoch - _slides[i].LastSeenEpoch) >= 2)
                {
                    _slides[i].TargetGain = 0f;
                }
            }
        }
    }

    /// <summary>
    /// Triggers a note tied to ownerHwnd. pitchRatio keeps harmonics/chords locked proportionally during live resizing.
    /// </summary>
    public void TriggerNote(IntPtr ownerHwnd, TimbreKind timbre, double baseFreqHz, float velocity, float normalizedX, float pitchRatio = 1.0f)
    {
        float ratio = Math.Clamp(pitchRatio, 0.25f, 4.0f);
        float clampedFreq = (float)Math.Clamp(baseFreqHz * ratio, 45.0, 5200.0);
        float clampedVel = Math.Clamp(velocity, 0.05f, 1.0f);
        float pan = Math.Clamp(normalizedX * 2f - 1f, -0.82f, 0.82f);

        lock (_voiceLock)
        {
            AllocateVoiceLocked(ownerHwnd, timbre, ratio, clampedFreq, clampedVel, pan);
        }

        Interlocked.Increment(ref _totalTriggeredNotes);
    }

    /// <summary>
    /// Triggers a cascading 6-note scale-matched arpeggio burst when dual-window squeeze plasma erupts.
    /// </summary>
    public void TriggerPlasmaArpeggio(IntPtr ownerHwnd, double baseFreqHz, float normalizedX, ScaleKind scale = ScaleKind.MajorPentatonic)
    {
        int[] semitoneSteps = AcousticPitch.GetArpeggioSemitones(scale);
        float basePan = Math.Clamp(normalizedX * 2f - 1f, -0.68f, 0.68f);

        lock (_voiceLock)
        {
            for (int i = 0; i < semitoneSteps.Length; i++)
            {
                float ratio = (float)Math.Pow(2.0, semitoneSteps[i] / 12.0);
                float freq = (float)Math.Clamp(baseFreqHz * ratio, 90.0, 4600.0);
                float pan = Math.Clamp(basePan + (i % 2 == 0 ? -0.24f : 0.24f), -0.88f, 0.88f);
                TimbreKind timbre = i % 3 == 0 ? TimbreKind.CyberFmBell : i % 3 == 1 ? TimbreKind.MusicBox : TimbreKind.WoodenMarimba;
                ScheduleNoteLocked(i * 0.048f, ownerHwnd, timbre, ratio, freq, 0.82f - i * 0.06f, pan);
            }
        }
    }

    /// <summary>
    /// Gently fades out all ringing slide resonators (e.g. when pausing).
    /// </summary>
    public void SilenceSlidesAndScheduled()
    {
        lock (_voiceLock)
        {
            for (int i = 0; i < _slides.Length; i++)
                _slides[i].TargetGain = 0f;
            for (int i = 0; i < _scheduled.Length; i++)
                _scheduled[i].Active = false;
        }
    }

    /// <summary>
    /// Bends all ringing voices bound to hwnd proportionally via PitchRatio AND drives a slide voice while actively resizing.
    /// </summary>
    public void UpdateWindowPitch(IntPtr hwnd, double newBaseFreqHz, float widthVelocityPxPerSec, TimbreKind timbre, float normalizedX, bool isMutedTile = false)
    {
        if (hwnd == IntPtr.Zero)
            return;

        float baseFreq = (float)Math.Clamp(newBaseFreqHz, 45.0, 4200.0);
        float absVel = MathF.Abs(widthVelocityPxPerSec);
        float pan = Math.Clamp(normalizedX * 2f - 1f, -0.8f, 0.8f);

        lock (_voiceLock)
        {
            for (int i = 0; i < MaxVoices; i++)
            {
                if (_voices[i].Active && _voices[i].OwnerHwnd == hwnd)
                {
                    _voices[i].TargetFreq = Math.Clamp(baseFreq * _voices[i].PitchRatio, 45f, 5200f);
                }
            }

            int slot = -1;
            int freeSlot = -1;
            for (int i = 0; i < _slides.Length; i++)
            {
                if (_slides[i].Active && _slides[i].Hwnd == hwnd)
                {
                    slot = i;
                    break;
                }
                if (!_slides[i].Active && freeSlot < 0)
                    freeSlot = i;
            }

            if (absVel > 16f && !isMutedTile)
            {
                float slideGain = Math.Clamp(absVel / 560f, 0.06f, 0.30f);
                if (slot < 0 && freeSlot >= 0)
                {
                    slot = freeSlot;
                    _slides[slot] = new SlideResonator
                    {
                        Active = true,
                        Hwnd = hwnd,
                        Timbre = timbre,
                        LastSeenEpoch = _pitchEpoch,
                        CurrentFreq = baseFreq,
                        TargetFreq = baseFreq,
                        CurrentGain = 0f,
                        TargetGain = slideGain,
                        Pan = pan,
                        IdleTimer = 0f
                    };
                }
                else if (slot >= 0)
                {
                    _slides[slot].TargetFreq = baseFreq;
                    _slides[slot].TargetGain = slideGain;
                    _slides[slot].Pan = pan;
                    _slides[slot].Timbre = timbre;
                    _slides[slot].LastSeenEpoch = _pitchEpoch;
                    _slides[slot].IdleTimer = 0f;
                }
            }
            else if (slot >= 0)
            {
                _slides[slot].TargetFreq = baseFreq;
                _slides[slot].TargetGain = 0f;
                _slides[slot].LastSeenEpoch = _pitchEpoch;
            }
        }
    }

    private void AllocateVoiceLocked(IntPtr ownerHwnd, TimbreKind timbre, float pitchRatio, float freq, float velocity, float pan)
    {
        int chosen = -1;
        for (int i = 0; i < MaxVoices; i++)
        {
            int idx = (_nextVoiceCursor + i) % MaxVoices;
            if (!_voices[idx].Active)
            {
                chosen = idx;
                break;
            }
        }

        if (chosen < 0)
        {
            // Steal oldest voice
            float maxAge = -1f;
            chosen = 0;
            for (int i = 0; i < MaxVoices; i++)
            {
                if (_voices[i].Age > maxAge)
                {
                    maxAge = _voices[i].Age;
                    chosen = i;
                }
            }
        }

        _nextVoiceCursor = (chosen + 1) % MaxVoices;

        float maxDur = timbre switch
        {
            TimbreKind.WoodenMarimba => 1.55f,
            TimbreKind.WarmAnalogPad => 2.40f, // Felt Piano
            TimbreKind.CyberFmBell => 2.60f,   // Vibraphone
            TimbreKind.DeepSubBass => 1.85f,   // Velvet Bass
            TimbreKind.MusicBox => 2.20f,      // Celesta
            _ => 2.30f                         // Glass Harp
        };

        _voices[chosen] = new Voice
        {
            Active = true,
            OwnerHwnd = ownerHwnd,
            Timbre = timbre,
            PitchRatio = pitchRatio,
            CurrentFreq = freq,
            TargetFreq = freq,
            Velocity = velocity,
            Pan = pan,
            Age = 0f,
            MaxDuration = maxDur,
            Phase1 = 0f,
            Phase2 = 0f,
            Phase3 = 0f,
            FilterLow = 0f,
            FilterBand = 0f,
            NoiseSeed = (uint)(0x9E3779B9u ^ (uint)(chosen * 7919) ^ (uint)Environment.TickCount)
        };
    }

    private void ScheduleNoteLocked(float delaySec, IntPtr ownerHwnd, TimbreKind timbre, float pitchRatio, float freq, float velocity, float pan)
    {
        for (int i = 0; i < MaxScheduledNotes; i++)
        {
            if (!_scheduled[i].Active)
            {
                _scheduled[i] = new ScheduledNote
                {
                    Active = true,
                    DelaySec = delaySec,
                    OwnerHwnd = ownerHwnd,
                    Timbre = timbre,
                    PitchRatio = pitchRatio,
                    FreqHz = freq,
                    Velocity = Math.Clamp(velocity, 0.08f, 1.0f),
                    Pan = pan
                };
                return;
            }
        }
    }

    /// <summary>
    /// Renders interleaved stereo 16-bit PCM frames. Used both by live waveOut and offline --selftest.
    /// </summary>
    public void RenderStereoPcm16(Span<short> destination, int frameCount)
    {
        const float dt = 1f / SampleRate;
        const float twoPi = MathF.PI * 2f;
        float targetMaster = _muted ? 0f : _masterVolume;
        float wet = _reverbMix;
        float dry = 1f - wet * 0.45f;
        float peakL = 0f;
        float peakR = 0f;
        WavRecorder? recorderRef;

        lock (_voiceLock)
        {
            recorderRef = _recorder;

            for (int f = 0; f < frameCount; f++)
            {
                // Smooth master gain ramp to eliminate mute/volume clicks
                _currentMaster += (targetMaster - _currentMaster) * 0.0035f;
                if (MathF.Abs(_currentMaster) < 1e-6f && targetMaster == 0f)
                    _currentMaster = 0f;

                // Advance scheduled arpeggio notes
                for (int s = 0; s < MaxScheduledNotes; s++)
                {
                    if (!_scheduled[s].Active)
                        continue;

                    _scheduled[s].DelaySec -= dt;
                    if (_scheduled[s].DelaySec <= 0f)
                    {
                        ScheduledNote sn = _scheduled[s];
                        _scheduled[s].Active = false;
                        AllocateVoiceLocked(sn.OwnerHwnd, sn.Timbre, sn.PitchRatio, sn.FreqHz, sn.Velocity, sn.Pan);
                        Interlocked.Increment(ref _totalTriggeredNotes);
                    }
                }

                float mixL = 0f;
                float mixR = 0f;

                // 1. Render struck/plucked polyphonic voices
                for (int v = 0; v < MaxVoices; v++)
                {
                    ref Voice voice = ref _voices[v];
                    if (!voice.Active)
                        continue;

                    voice.Age += dt;
                    float remaining = voice.MaxDuration - voice.Age;
                    if (remaining <= 0f)
                    {
                        voice.Active = false;
                        continue;
                    }

                    // Smooth real-time trombone pitch glide
                    voice.CurrentFreq += (voice.TargetFreq - voice.CurrentFreq) * 0.0040f;
                    float sample = SynthesizeVoiceSample(ref voice, dt, twoPi);

                    // Soft 25ms tail fade-out so voices never click off
                    if (remaining < 0.025f)
                        sample *= remaining / 0.025f;

                    float angle = (voice.Pan + 1f) * (MathF.PI * 0.25f);
                    mixL += sample * MathF.Cos(angle);
                    mixR += sample * MathF.Sin(angle);
                }

                // 2. Render continuous window-resize trombone slide voices
                for (int i = 0; i < _slides.Length; i++)
                {
                    ref SlideResonator sl = ref _slides[i];
                    if (!sl.Active)
                        continue;

                    sl.CurrentFreq += (sl.TargetFreq - sl.CurrentFreq) * 0.0036f;
                    float gainRate = sl.TargetGain > sl.CurrentGain ? 0.0045f : 0.0018f;
                    sl.CurrentGain += (sl.TargetGain - sl.CurrentGain) * gainRate;

                    if (sl.TargetGain <= 0.0001f)
                    {
                        sl.IdleTimer += dt;
                        if (sl.IdleTimer > 0.14f && sl.CurrentGain < 0.0008f)
                        {
                            sl.Active = false;
                            continue;
                        }
                    }

                    sl.VibratoPhase += twoPi * 5.4f * dt;
                    if (sl.VibratoPhase > twoPi) sl.VibratoPhase -= twoPi;
                    float vib = 1f + 0.0038f * MathF.Sin(sl.VibratoPhase);
                    float freq = sl.CurrentFreq * vib;

                    // Ethereal bowed crystal glass harmonica glide while resizing
                    sl.Phase1 += twoPi * freq * dt;
                    if (sl.Phase1 > twoPi) sl.Phase1 -= twoPi;
                    float harmonicRatio = sl.Timbre == TimbreKind.DeepSubBass ? 0.5f : 2.0f;
                    sl.Phase2 += twoPi * (freq * harmonicRatio) * dt;
                    if (sl.Phase2 > twoPi) sl.Phase2 -= twoPi;

                    float sig = (0.80f * MathF.Sin(sl.Phase1) + 0.20f * MathF.Sin(sl.Phase2)) * sl.CurrentGain * 0.38f;

                    float angle = (sl.Pan + 1f) * (MathF.PI * 0.25f);
                    mixL += sig * MathF.Cos(angle);
                    mixR += sig * MathF.Sin(angle);
                }

                // 3. Soft damped stereo ping-pong echo + Lush Hall Reverb + Soft Limiter
                float dOutL = _delayL[_dIdxL];
                float dOutR = _delayR[_dIdxR];
                _dLpL += 0.24f * (dOutL - _dLpL);
                _dLpR += 0.24f * (dOutR - _dLpR);
                if (MathF.Abs(_dLpL) < 1e-18f) _dLpL = 0f;
                if (MathF.Abs(_dLpR) < 1e-18f) _dLpR = 0f;
                _delayL[_dIdxL] = mixL * 0.55f + _dLpR * 0.34f;
                _delayR[_dIdxR] = mixR * 0.55f + _dLpL * 0.34f;
                if (++_dIdxL >= _delayL.Length) _dIdxL = 0;
                if (++_dIdxR >= _delayR.Length) _dIdxR = 0;

                float echoSend = wet * 0.32f;
                float revInL = mixL + _dLpL * echoSend;
                float revInR = mixR + _dLpR * echoSend;
                ApplyStereoReverb(revInL, revInR, out float revL, out float revR);
                float outL = MathF.Tanh((mixL * dry + _dLpL * echoSend + revL * wet) * _currentMaster);
                float outR = MathF.Tanh((mixR * dry + _dLpR * echoSend + revR * wet) * _currentMaster);

                float absL = MathF.Abs(outL);
                float absR = MathF.Abs(outR);
                if (absL > peakL) peakL = absL;
                if (absR > peakR) peakR = absR;

                destination[f * 2] = (short)Math.Clamp((int)(outL * 32000f), short.MinValue, short.MaxValue);
                destination[f * 2 + 1] = (short)Math.Clamp((int)(outR * 32000f), short.MinValue, short.MaxValue);
            }
        }

        // Smooth VU meter update
        float prevL = Volatile.Read(ref _meterL);
        float prevR = Volatile.Read(ref _meterR);
        Volatile.Write(ref _meterL, peakL > prevL ? peakL : prevL * 0.86f + peakL * 0.14f);
        Volatile.Write(ref _meterR, peakR > prevR ? peakR : prevR * 0.86f + peakR * 0.14f);

        recorderRef?.Enqueue(destination, frameCount);
        Interlocked.Add(ref _totalRenderedFrames, frameCount);
    }

    private static float SynthesizeVoiceSample(ref Voice v, float dt, float twoPi)
    {
        float t = v.Age;
        float freq = v.CurrentFreq;

        switch (v.Timbre)
        {
            case TimbreKind.WoodenMarimba:
            {
                // Concert rosewood marimba with soft yarn-mallet touch
                float attack = Math.Min(1f, t / 0.0042f);
                float bright = 0.55f + 0.45f * v.Velocity;
                float envFund = attack * MathF.Exp(-t * 3.1f);
                float envBar2 = attack * MathF.Exp(-t * 14.5f) * bright;
                float envStrike = MathF.Exp(-t * 72.0f);

                v.Phase1 += twoPi * freq * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (freq * 3.98f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;

                v.NoiseSeed ^= v.NoiseSeed << 13;
                v.NoiseSeed ^= v.NoiseSeed >> 17;
                v.NoiseSeed ^= v.NoiseSeed << 5;
                float white = ((v.NoiseSeed & 0xFFFF) / 32768f) - 1f;
                v.FilterBand += 0.14f * (white - v.FilterBand);

                float sig = 0.78f * MathF.Sin(v.Phase1) * envFund
                          + 0.20f * MathF.Sin(v.Phase2) * envBar2
                          + 0.10f * v.FilterBand * envStrike;
                return sig * v.Velocity * 0.50f;
            }

            case TimbreKind.WarmAnalogPad:
            {
                // Intimate Felt Piano (Nils Frahm / soft upright felt hammer)
                float attack = Math.Min(1f, t / 0.009f);
                float bright = 0.42f + 0.58f * v.Velocity;
                v.Phase1 += twoPi * (freq * 0.9992f) * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (freq * 2.0006f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;
                v.Phase3 += twoPi * (freq * 3.0018f) * dt;
                if (v.Phase3 > twoPi) v.Phase3 -= twoPi;

                v.NoiseSeed ^= v.NoiseSeed << 13;
                v.NoiseSeed ^= v.NoiseSeed >> 17;
                v.NoiseSeed ^= v.NoiseSeed << 5;
                float white = ((v.NoiseSeed & 0xFFFF) / 32768f) - 1f;
                v.FilterBand += 0.08f * (white - v.FilterBand);
                float feltThump = v.FilterBand * MathF.Exp(-t * 48f) * 0.16f;

                float h1 = MathF.Sin(v.Phase1) * MathF.Exp(-t * 1.65f);
                float h2 = 0.30f * bright * MathF.Sin(v.Phase2) * MathF.Exp(-t * 3.4f);
                float h3 = 0.10f * bright * MathF.Sin(v.Phase3) * MathF.Exp(-t * 7.2f);
                float raw = (h1 + h2 + h3) * attack + feltThump;
                v.FilterLow += 0.28f * (raw - v.FilterLow);
                return v.FilterLow * v.Velocity * 0.52f;
            }

            case TimbreKind.CyberFmBell:
            {
                // Concert Vibraphone (pure aluminum bar + gentle 5.0Hz motor tremolo)
                float attack = Math.Min(1f, t / 0.0055f);
                float envFund = attack * MathF.Exp(-t * 1.55f);
                float envBar = attack * MathF.Exp(-t * 12.0f) * (0.45f + 0.55f * v.Velocity);
                float motor = 0.84f + 0.16f * MathF.Sin(twoPi * 5.0f * t);

                v.Phase1 += twoPi * freq * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (freq * 4.0f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;

                float sig = (0.82f * MathF.Sin(v.Phase1) * envFund * motor
                           + 0.18f * MathF.Sin(v.Phase2) * envBar);
                return sig * v.Velocity * 0.44f;
            }

            case TimbreKind.DeepSubBass:
            {
                // Smooth monotonic Velvet Bass (rich warm octave below, audible on laptop speakers)
                float bassFreq = Math.Clamp(freq * 0.5f, 65f, 2200f);
                float attack = Math.Min(1f, t / 0.014f);
                float env = attack * MathF.Exp(-t * 2.2f);

                v.Phase1 += twoPi * bassFreq * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (bassFreq * 2.0f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;
                v.Phase3 += twoPi * (bassFreq * 3.0f) * dt;
                if (v.Phase3 > twoPi) v.Phase3 -= twoPi;

                float sig = 0.72f * MathF.Sin(v.Phase1)
                          + (0.28f * MathF.Exp(-t * 4.5f) + 0.10f) * MathF.Sin(v.Phase2)
                          + 0.06f * MathF.Exp(-t * 9.0f) * MathF.Sin(v.Phase3);
                return sig * env * v.Velocity * 0.52f;
            }

            case TimbreKind.MusicBox:
            {
                // Delicate Celesta (angelic octave-up bell with soft felt kiss)
                float boxFreq = Math.Clamp(freq * 2.0f, 180f, 4400f);
                float attack = Math.Min(1f, t / 0.0028f);
                v.Phase1 += twoPi * boxFreq * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (boxFreq * 2.0f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;
                v.Phase3 += twoPi * (boxFreq * 3.0f) * dt;
                if (v.Phase3 > twoPi) v.Phase3 -= twoPi;

                float h1 = MathF.Sin(v.Phase1) * MathF.Exp(-t * 2.1f);
                float h2 = 0.18f * MathF.Sin(v.Phase2) * MathF.Exp(-t * 9.0f);
                float h3 = 0.07f * MathF.Sin(v.Phase3) * MathF.Exp(-t * 18.0f);
                return (h1 + h2 + h3) * attack * v.Velocity * 0.34f;
            }

            default: // CrystalPluck -> Glass Harp
            {
                // Ethereal bowed/plucked Crystal Glass Harp
                float attack = Math.Min(1f, t / 0.014f);
                v.Phase1 += twoPi * freq * dt;
                if (v.Phase1 > twoPi) v.Phase1 -= twoPi;
                v.Phase2 += twoPi * (freq * 2.001f) * dt;
                if (v.Phase2 > twoPi) v.Phase2 -= twoPi;
                v.Phase3 += twoPi * (freq * 3.002f) * dt;
                if (v.Phase3 > twoPi) v.Phase3 -= twoPi;

                float h1 = MathF.Sin(v.Phase1) * MathF.Exp(-t * 1.95f);
                float h2 = 0.24f * MathF.Sin(v.Phase2) * MathF.Exp(-t * 4.8f);
                float h3 = 0.08f * MathF.Sin(v.Phase3) * MathF.Exp(-t * 10.5f);
                return (h1 + h2 + h3) * attack * v.Velocity * 0.44f;
            }
        }
    }

    private void ApplyStereoReverb(float inL, float inR, out float outL, out float outR)
    {
        const float feedback = 0.78f;
        const float damp = 0.34f;

        float cL = ProcessComb(_combL1, ref _cIdxL1, ref _combStoreL1, inL, feedback, damp)
                 + ProcessComb(_combL2, ref _cIdxL2, ref _combStoreL2, inL, feedback, damp)
                 + ProcessComb(_combL3, ref _cIdxL3, ref _combStoreL3, inL, feedback, damp)
                 + ProcessComb(_combL4, ref _cIdxL4, ref _combStoreL4, inL, feedback, damp);

        float cR = ProcessComb(_combR1, ref _cIdxR1, ref _combStoreR1, inR, feedback, damp)
                 + ProcessComb(_combR2, ref _cIdxR2, ref _combStoreR2, inR, feedback, damp)
                 + ProcessComb(_combR3, ref _cIdxR3, ref _combStoreR3, inR, feedback, damp)
                 + ProcessComb(_combR4, ref _cIdxR4, ref _combStoreR4, inR, feedback, damp);

        outL = ProcessAllpass(_allpassL, ref _apIdxL, cL * 0.25f);
        outR = ProcessAllpass(_allpassR, ref _apIdxR, cR * 0.25f);
    }

    private static float ProcessComb(float[] buf, ref int idx, ref float filterStore, float input, float feedback, float damp)
    {
        float output = buf[idx];
        filterStore = output * (1f - damp) + filterStore * damp;
        if (MathF.Abs(filterStore) < 1e-18f) filterStore = 0f;
        float next = input + filterStore * feedback;
        if (MathF.Abs(next) < 1e-18f) next = 0f;
        buf[idx] = next;
        if (++idx >= buf.Length) idx = 0;
        return output;
    }

    private static float ProcessAllpass(float[] buf, ref int idx, float input)
    {
        const float g = 0.5f;
        float bufOut = buf[idx];
        float output = -input + bufOut;
        float next = input + bufOut * g;
        if (MathF.Abs(next) < 1e-18f) next = 0f;
        buf[idx] = next;
        if (++idx >= buf.Length) idx = 0;
        return output;
    }

    public void Dispose()
    {
        // Idempotent atomic guard prevents double-dispose races and blocks new recordings
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        // 1. Signal the real-time audio loop to stop before touching WinMM handles or pinned buffers
        Volatile.Write(ref _running, false);
        AutoResetEvent? waveEvent = _waveEvent;
        try { waveEvent?.Set(); } catch (ObjectDisposedException) { }

        // 2. Wait for the audio thread to exit cleanly; if a driver stalls, waveOutReset unblocks it safely
        bool audioExited = true;
        Thread? audioThread = _audioThread;
        if (audioThread != null && audioThread.IsAlive)
        {
            audioExited = audioThread.Join(500);
            if (!audioExited)
            {
                lock (_waveIoLock)
                {
                    if (_hWaveOut != IntPtr.Zero)
                        NativeMethods.waveOutReset(_hWaveOut);
                }
                try { waveEvent?.Set(); } catch (ObjectDisposedException) { }
                audioExited = audioThread.Join(1500);
            }
        }
        _audioThread = null;

        // 3. Flush and close any active WAV recorder safely (safe even if audio thread just finished its last Enqueue)
        StopRecording();

        // 4. Only unprepare buffers, free pinned GCHandles, close waveOut, and dispose the callback event
        //    once the audio thread is confirmed dead — avoiding use-after-free in WinMM or AudioFeedLoop.
        if (audioExited)
        {
            lock (_waveIoLock)
            {
                if (_hWaveOut != IntPtr.Zero)
                {
                    NativeMethods.waveOutReset(_hWaveOut);

                    if (_waveBuffers != null)
                    {
                        int hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();
                        foreach (WaveBuffer wb in _waveBuffers)
                        {
                            bool canFree = true;
                            if (wb.Prepared && wb.HeaderHandle.IsAllocated)
                            {
                                IntPtr hdrPtr = wb.HeaderHandle.AddrOfPinnedObject();
                                int rc = NativeMethods.waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);
                                // Retry briefly if WinMM reports WAVERR_STILLPLAYING (33)
                                for (int retry = 0; retry < 10 && rc == 33; retry++)
                                {
                                    Thread.Sleep(10);
                                    NativeMethods.waveOutReset(_hWaveOut);
                                    rc = NativeMethods.waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);
                                }
                                if (rc == 0)
                                    wb.Prepared = false;
                                else
                                    canFree = false;
                            }

                            if (canFree)
                            {
                                if (wb.HeaderHandle.IsAllocated)
                                    wb.HeaderHandle.Free();
                                if (wb.SamplesHandle.IsAllocated)
                                    wb.SamplesHandle.Free();
                            }
                        }
                        _waveBuffers = null;
                    }

                    NativeMethods.waveOutClose(_hWaveOut);
                    _hWaveOut = IntPtr.Zero;
                }
            }

            // Dispose the event handle ONLY after waveOutClose completes so WinMM cannot signal a closed handle
            _waveEvent = null;
            waveEvent?.Dispose();
        }

        if (_timerPeriodSet)
        {
            NativeMethods.timeEndPeriod(1);
            _timerPeriodSet = false;
        }
    }
}
