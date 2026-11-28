namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeInputHost
{
    public static void Write(Action<string, string> add, bool hasContract) => add("NativeHost/Input/NativeInputAdapter.cs", Source.Replace("/*CONTRACT*/", hasContract ? ": global::INativeTiming" : ""));

    private const string Source = """
        using System.Windows;
        using System.Windows.Input;
        namespace NativeHost;

        public sealed class NativeInputAdapter /*CONTRACT*/
        {
            private readonly object _sync = new();
            private readonly HashSet<Key> _held = new();
            private readonly byte[,] _latch = { { 255, 255 }, { 255, 255 } };
            private readonly byte[,] _direction = new byte[2, 2];
            private int _mode = 1;
            public int Mode { get { lock (_sync) return _mode; } set { lock (_sync) { _mode = value; _held.Clear(); } } }
            private static readonly Key[] Matrix =
            [
                Key.Back, Key.Enter, Key.Right, Key.F7, Key.F1, Key.F3, Key.F5, Key.Down,
                Key.D3, Key.W, Key.A, Key.D4, Key.Z, Key.S, Key.E, Key.LeftShift,
                Key.D5, Key.R, Key.D, Key.D6, Key.C, Key.F, Key.T, Key.X,
                Key.D7, Key.Y, Key.G, Key.D8, Key.B, Key.H, Key.U, Key.V,
                Key.D9, Key.I, Key.J, Key.D0, Key.M, Key.K, Key.O, Key.N,
                Key.OemPlus, Key.P, Key.L, Key.OemMinus, Key.OemPeriod, Key.OemSemicolon, Key.OemOpenBrackets, Key.OemComma,
                Key.OemBackslash, Key.OemCloseBrackets, Key.OemQuotes, Key.Home, Key.RightShift, Key.OemQuestion, Key.OemTilde, Key.Divide,
                Key.D1, Key.None, Key.LeftCtrl, Key.D2, Key.Space, Key.LeftAlt, Key.Q, Key.Escape
            ];
            public void Attach(Window window)
            {
                window.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, e) => Change(e, true)), true);
                window.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler((_, e) => Change(e, false)), true);
                window.Deactivated += (_, _) => { lock (_sync) _held.Clear(); };
            }
            private void Change(KeyEventArgs e, bool down)
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                lock (_sync) { if (down) _held.Add(key); else _held.Remove(key); }
                // Preserve normal Windows Alt shortcuts and toolbar navigation.
                if (Keyboard.Modifiers == ModifierKeys.Alt) return;
                if (e.OriginalSource is System.Windows.Controls.ComboBoxItem or System.Windows.Controls.ComboBox) return;
                if (Array.IndexOf(Matrix, key) >= 0 || key is Key.Up or Key.Left or Key.F2 or Key.F4 or Key.F6 or Key.F8) e.Handled = true;
            }
            private bool Down(Key key) => _held.Contains(key);
            private int Joystick() => (Down(Key.Up) ? 1 : 0) | (Down(Key.Down) ? 2 : 0) | (Down(Key.Left) ? 4 : 0) | (Down(Key.Right) ? 8 : 0) | (Down(Key.Space) ? 16 : 0);
            public (byte, byte, ulong) SampleNative()
            {
                lock (_sync)
                {
                    ulong keys = 0;
                    if (_mode == 0)
                    {
                        for (int i = 0; i < 64; i++) if (Matrix[i] != Key.None && Down(Matrix[i])) keys |= 1UL << i;
                        void Shifted(Key key, int index) { if (Down(key)) keys |= (1UL << index) | (1UL << 15); }
                        Shifted(Key.Up, 7); Shifted(Key.Left, 2); Shifted(Key.F2, 4); Shifted(Key.F4, 5); Shifted(Key.F6, 6); Shifted(Key.F8, 3);
                    }
                    return ((byte)(_mode is 1 or 3 ? Joystick() : 0), (byte)(_mode is 2 or 3 ? Joystick() : 0), keys);
                }
            }
            public byte ReadPort(int chip, int port)
            {
                lock (_sync)
                {
                    int a = _latch[chip, 0] | (~_direction[chip, 0] & 255);
                    int b = _latch[chip, 1] | (~_direction[chip, 1] & 255);
                    if (chip == 0)
                    {
                        if (_mode is 2 or 3) a &= ~Joystick();
                        if (_mode is 1 or 3) b &= ~Joystick();
                        if (_mode == 0)
                        {
                            ulong keys = 0;
                            for (int i = 0; i < 64; i++) if (Matrix[i] != Key.None && Down(Matrix[i])) keys |= 1UL << i;
                            void Shifted(Key key, int index) { if (Down(key)) keys |= (1UL << index) | (1UL << 15); }
                            Shifted(Key.Up, 7); Shifted(Key.Left, 2); Shifted(Key.F2, 4); Shifted(Key.F4, 5); Shifted(Key.F6, 6); Shifted(Key.F8, 3);
                            // Propagate low levels through closed matrix switches in both directions.
                            for (int pass = 0; pass < 16; pass++)
                                for (int i = 0; i < 64; i++) if ((keys & (1UL << i)) != 0)
                                {
                                    int row = 1 << (i / 8), col = 1 << (i % 8);
                                    if ((a & row) == 0 || (b & col) == 0) { a &= ~row; b &= ~col; }
                                }
                        }
                    }
                    return (byte)(port == 0 ? a : b);
                }
            }
            public void WritePort(int chip, int port, byte value) { lock (_sync) _latch[chip, port] = value; }
            public void SetPortDirection(int chip, int port, byte value) { lock (_sync) _direction[chip, port] = value; }
            private readonly int[,] _timerLatch = new int[2, 2];
            private readonly int[,] _counter = new int[2, 2];
            private readonly byte[,] _control = new byte[2, 2];
            private readonly byte[] _pending = new byte[2], _mask = new byte[2];
            private int _raster, _rasterCompare;
            private byte _vicPending, _vicMask;
            public bool IrqPending => (_pending[0] & _mask[0]) != 0 || (_vicPending & _vicMask) != 0;
            public bool NmiPending => (_pending[1] & _mask[1]) != 0;
            public void SetTimerLatch(int chip, int timer, int highByte, byte value)
            {
                int shift = highByte * 8;
                _timerLatch[chip, timer] = (_timerLatch[chip, timer] & ~(255 << shift)) | (value << shift);
                if (highByte == 1 && (_control[chip, timer] & 1) == 0) _counter[chip, timer] = _timerLatch[chip, timer];
            }
            public void SetTimerControl(int chip, int timer, byte value)
            {
                if ((value & (timer == 0 ? 32 : 96)) != 0) throw new NotSupportedException("External CIA timer clock is not supported.");
                if ((value & 16) != 0) _counter[chip, timer] = _timerLatch[chip, timer];
                _control[chip, timer] = (byte)(value & ~16);
            }
            public void SetCiaInterruptMask(int chip, byte value) => _mask[chip] = (byte)((value & 128) != 0 ? _mask[chip] | (value & 31) : _mask[chip] & ~(value & 31));
            public byte ReadCiaInterrupt(int chip)
            {
                byte value = (byte)(_pending[chip] | ((_pending[chip] & _mask[chip]) != 0 ? 128 : 0));
                _pending[chip] = 0;
                return value;
            }
            public byte ReadRasterLow() => (byte)_raster;
            public byte ReadRasterHigh(byte control) => (byte)((control & 127) | ((_raster >> 1) & 128));
            public void SetRasterCompareHigh(byte value) => _rasterCompare = (_rasterCompare & 255) | ((value & 128) << 1);
            public void SetRasterCompareLow(byte value) => _rasterCompare = (_rasterCompare & 256) | value;
            public void AcknowledgeRasterInterrupt(byte value) => _vicPending &= (byte)~value;
            public void SetVicInterruptMask(byte value) => _vicMask = (byte)(value & 15);
            public byte ReadVicInterrupt() => (byte)(_vicPending | ((_vicPending & _vicMask) != 0 ? 128 : 0));
            // PAL frame approximation; not instruction-cycle timing.
            public void AdvanceRasterLine()
            {
                _raster = (_raster + 1) % 312;
                if (_raster == _rasterCompare) _vicPending |= 1;
                for (int chip = 0; chip < 2; chip++)
                    for (int timer = 0; timer < 2; timer++)
                        for (int cycle = 0; cycle < 63 && (_control[chip, timer] & 1) != 0; cycle++)
                        {
                            if (_counter[chip, timer]-- != 0) continue;
                            _pending[chip] |= (byte)(1 << timer);
                            _counter[chip, timer] = _timerLatch[chip, timer];
                            if ((_control[chip, timer] & 8) != 0) _control[chip, timer] &= 254;
                        }
            }
        }
        """;
}
