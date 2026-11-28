namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeAudioHost
{
    public static void Write(Action<string, string> add, bool hasContract)
    {
        if (hasContract) add("NativeHost/Audio/NativeAudioAdapter.cs", Source);
    }

    private const string Source = """
        using NAudio.Wave;
        using NAudio.Wave.SampleProviders;

        namespace NativeHost;

        // Sample-based approximation, not a cycle-accurate SID chip.
        public sealed class NativeAudioAdapter : global::INativeAudio, ISampleProvider, IDisposable
        {
            private const int Rate = 48000;
            private readonly object _sync = new();
            private readonly byte[] _registers = new byte[25];
            private readonly double[] _phase = new double[3], _envelope = new double[3];
            private readonly int[] _stage = new int[3];
            private readonly uint[] _noise = [0x7FFFF8, 0x6FFFF8, 0x5FFFF8];
            private readonly double _clock;
            private WaveOut? _output;
            private bool _disposed;
            private double _low, _band;
            private static readonly double[] Attack = [.002,.008,.016,.024,.038,.056,.068,.080,.100,.250,.500,.800,1,3,5,8];
            private static readonly double[] Release = [.006,.024,.048,.072,.114,.168,.204,.240,.300,.750,1.5,2.4,3,9,15,24];
            public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1);

            public NativeAudioAdapter(bool ntsc = false) => _clock = ntsc ? 1022727 : 985248;

            public void Start()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_output != null) return;
                var output = new WaveOut();
                try { output.Init(new SampleToWaveProvider(this)); output.Play(); _output = output; }
                catch { output.Dispose(); throw; }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _output?.Stop();
                _output?.Dispose();
                _output = null;
            }

            private void Write(int voice, int offset, byte value)
            {
                if ((uint)voice >= 3) throw new ArgumentOutOfRangeException(nameof(voice));
                lock (_sync)
                {
                    int index = voice * 7 + offset;
                    if (offset == 4)
                    {
                        bool oldGate = (_registers[index] & 1) != 0;
                        bool gate = (value & 1) != 0;
                        if (gate != oldGate) _stage[voice] = gate ? 1 : 3;
                        if ((value & 8) != 0) { _phase[voice] = 0; _noise[voice] = 0x7FFFF8; }
                    }
                    _registers[index] = value;
                }
            }
            private void Global(int index, byte value) { lock (_sync) _registers[index] = value; }
            public void SetFrequencyLow(int voice, byte value) => Write(voice, 0, value);
            public void SetFrequencyHigh(int voice, byte value) => Write(voice, 1, value);
            public void SetPulseWidthLow(int voice, byte value) => Write(voice, 2, value);
            public void SetPulseWidthHigh(int voice, byte value) => Write(voice, 3, value);
            public void SetVoiceControl(int voice, byte value) => Write(voice, 4, value);
            public void SetAttackDecay(int voice, byte value) => Write(voice, 5, value);
            public void SetSustainRelease(int voice, byte value) => Write(voice, 6, value);
            public void SetFilterCutoffLow(byte value) => Global(21, value);
            public void SetFilterCutoffHigh(byte value) => Global(22, value);
            public void SetFilterResonanceRouting(byte value) => Global(23, value);
            public void SetFilterModeVolume(byte value) => Global(24, value);

            public int Read(float[] buffer, int offset, int count)
            {
                return Read(buffer.AsSpan(offset, count));
            }

            public int Read(Span<float> buffer)
            {
                lock (_sync)
                {
                    for (int n = 0; n < buffer.Length; n++) buffer[n] = Next();
                }
                return buffer.Length;
            }

            private float Next()
            {
                Span<bool> wrapped = stackalloc bool[3];
                wrapped.Clear();
                for (int i = 0; i < 3; i++)
                {
                    int r = i * 7;
                    int control = _registers[r + 4];
                    if ((control & 8) != 0) { _phase[i] = 0; continue; }
                    double step = (_registers[r] | (_registers[r + 1] << 8)) * _clock / 16777216.0 / Rate;
                    double old = _phase[i];
                    double next = old + step;
                    wrapped[i] = next >= 1;
                    _phase[i] = next - Math.Floor(next);
                    // Approximate noise clock from accumulator bit 19 rising edges.
                    int edges = (int)Math.Floor(next * 16 + .5) - (int)Math.Floor(old * 16 + .5);
                    for (int j = 0; j < edges; j++)
                        _noise[i] = ((_noise[i] << 1) | (((_noise[i] >> 22) ^ (_noise[i] >> 17)) & 1)) & 0x7FFFFF;
                }
                double dry = 0, filtered = 0;
                for (int i = 0; i < 3; i++)
                {
                    int r = i * 7, control = _registers[r + 4], previous = (i + 2) % 3;
                    if ((control & 2) != 0 && wrapped[previous]) _phase[i] = 0;
                    double sustain = (_registers[r + 6] >> 4) / 15.0;
                    switch (_stage[i])
                    {
                        case 1:
                            _envelope[i] = Math.Min(1, _envelope[i] + 1 / (Rate * Attack[_registers[r + 5] >> 4]));
                            if (_envelope[i] >= 1) _stage[i] = 2;
                            break;
                        case 2:
                            _envelope[i] = _envelope[i] > sustain ? Math.Max(sustain, _envelope[i] - 1 / (Rate * Release[_registers[r + 5] & 15])) : _envelope[i];
                            break;
                        case 3:
                            _envelope[i] = Math.Max(0, _envelope[i] - 1 / (Rate * Release[_registers[r + 6] & 15]));
                            break;
                    }
                    double phase = _phase[i], wave = 0;
                    int selected = 0;
                    if ((control & 16) != 0) { double triangle = 1 - 4 * Math.Abs(phase - .5); wave += (control & 4) != 0 && _phase[previous] >= .5 ? -triangle : triangle; selected++; }
                    if ((control & 32) != 0) { wave += 2 * phase - 1; selected++; }
                    if ((control & 64) != 0) { double width = (_registers[r + 2] | ((_registers[r + 3] & 15) << 8)) / 4096.0; wave += phase >= width ? 1 : -1; selected++; }
                    if ((control & 128) != 0) { wave += (_noise[i] >> 15) / 127.5 - 1; selected++; }
                    double sample = selected == 0 || (control & 8) != 0 ? 0 : wave / selected * _envelope[i];
                    if ((_registers[23] & (1 << i)) != 0) filtered += sample;
                    else if (i != 2 || (_registers[24] & 128) == 0) dry += sample;
                }
                int cutoff = (_registers[21] & 7) | (_registers[22] << 3);
                double f = 2 * Math.Sin(Math.PI * (30 + cutoff * 5000.0 / 2047) / Rate);
                double damping = 1.4 - (_registers[23] >> 4) * .06;
                _low += f * _band;
                double high = filtered - _low - damping * _band;
                _band += f * high;
                int mode = _registers[24];
                double mix = dry + ((mode & 16) != 0 ? _low : 0) + ((mode & 32) != 0 ? _band : 0) + ((mode & 64) != 0 ? high : 0);
                return (float)Math.Clamp(mix / 3 * (mode & 15) / 15.0, -1, 1);
            }
        }
        """;
}
