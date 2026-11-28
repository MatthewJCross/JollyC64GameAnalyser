using System.Text.Json;

namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeExecutionHost
{
    public static void Write(Action<string, string> add, string name, string source, IReadOnlyList<NativeRoutineRow> rows, bool live = false)
    {
        var entries = rows.Where(r => r.Status == "Linked candidate" && r.Address.StartsWith('$') && r.Address.Length == 5).Select(r => r.Address[1..]).Distinct().ToArray();
        bool graphics = source.Contains("public interface INativeGraphics", StringComparison.Ordinal);
        bool audio = source.Contains("public interface INativeAudio", StringComparison.Ordinal);
        bool timing = source.Contains("public interface INativeTiming", StringComparison.Ordinal);
        add("Assets/ExecutionPlan.json", JsonSerializer.Serialize(new { Enabled = live, Live = live, Startup = "", Frame = "", FrameCallbacks = Array.Empty<string>(), IrqCallback = "", NmiCallback = "", A = 0, X = 0, Y = 0, Carry = false, Zero = false, Negative = false, Overflow = false, DecimalMode = false, Available = entries, SampleValidated = rows.Where(r => r.Status == "Linked candidate" && r.Validation.StartsWith("Passed ", StringComparison.Ordinal)).Select(r => r.Address).ToArray(), ActivationBlocker = live ? "Experimental live execution; gameplay not yet tested." : "500 continuous intervals not validated." }, new JsonSerializerOptions { WriteIndented = true }));
        if (live) NativeLiveHost.Write(add, name, graphics, audio);
        string args = "_ram, " + (graphics ? "_graphics, " : "") + (audio ? "_audio!, " : "") + (timing ? "_input, " : "") + "_a, _x, _y, _carry, _zero, _negative, _overflow, _decimal";
        string cases = string.Join("\n", entries.Select(e => $"case \"{e}\": (_a, _x, _y, _carry, _zero, _negative, _overflow, _decimal) = NativeRoutines.Routine_{e}({args}); break;"));
        add(name + "/Game/NativeExecution.cs", Source.Replace("/*NAMESPACE*/", name).Replace("/*AUDIO_TYPE*/", audio ? "NativeAudioAdapter" : "object").Replace("/*CASES*/", cases).Replace("/*LIVE_FIELD*/", live ? "private LiveContinuation? _live;" : "").Replace("/*LIVE_INIT*/", live ? "if (_plan.Live && _plan.Enabled) _live = new LiveContinuation(root, _ram, graphics, input, audio);" : "").Replace("/*LIVE_TICK*/", live ? "if (_live != null) { _live.Tick(); return; }" : "").Replace("/*LIVE_ACTIVE*/", live ? "_live != null" : "false").Replace("/*LIVE_COLOUR*/", live ? "_live?.Colour(cell) ?? fallback" : "fallback").Replace("/*LIVE_BANK*/", live ? "_live?.Bank ?? fallback" : "fallback"));
    }

    private const string Source = """
        using System.IO;
        using System.Text.Json;
        namespace /*NAMESPACE*/;

        public sealed class NativeExecution
        {
            /*LIVE_FIELD*/
            public bool IsLive => /*LIVE_ACTIVE*/;
            public byte ReadColour(int cell, byte fallback) => /*LIVE_COLOUR*/;
            public int ReadBank(int fallback) => /*LIVE_BANK*/;
            private readonly byte[] _ram = new byte[65536];
            private readonly GraphicsAdapter _graphics;
            private readonly NativeInputAdapter _input;
            private readonly /*AUDIO_TYPE*/? _audio;
            private readonly Plan _plan;
            private readonly HashSet<int> _initialAddresses = new();
            public byte ReadVisual(int address, byte fallback) => IsLive || _initialAddresses.Contains(address) || _ram[address] != 0 ? _ram[address] : fallback;
            private bool _started;
            private byte _a, _x, _y;
            private bool _carry, _zero, _negative, _overflow, _decimal;
            public sealed class Plan
            {
                public bool Enabled { get; set; }
                public bool Live { get; set; }
                public string ActivationBlocker { get; set; } = "Gameplay not validated.";
                public string Startup { get; set; } = "";
                public string Frame { get; set; } = "";
                public string[] FrameCallbacks { get; set; } = [];
                public string IrqCallback { get; set; } = "";
                public string NmiCallback { get; set; } = "";
                public byte A { get; set; }
                public byte X { get; set; }
                public byte Y { get; set; }
                public bool Carry { get; set; }
                public bool Zero { get; set; }
                public bool Negative { get; set; }
                public bool Overflow { get; set; }
                public bool DecimalMode { get; set; }
            }
            public NativeExecution(GraphicsAdapter graphics, NativeInputAdapter input, /*AUDIO_TYPE*/? audio)
            {
                _graphics = graphics; _input = input; _audio = audio;
                string root = Path.Combine(AppContext.BaseDirectory, "Assets");
                _plan = JsonSerializer.Deserialize<Plan>(File.ReadAllText(Path.Combine(root, "ExecutionPlan.json"))) ?? throw new InvalidDataException("Missing execution plan.");
                var data = JsonSerializer.Deserialize<Dictionary<int, byte>>(File.ReadAllText(Path.Combine(root, "InitialData.json"))) ?? new();
                foreach (var pair in data)
                {
                    if ((uint)pair.Key >= _ram.Length) throw new InvalidDataException("Initial data address outside RAM.");
                    _ram[pair.Key] = pair.Value;
                    _initialAddresses.Add(pair.Key);
                }
                (_a, _x, _y, _carry, _zero, _negative, _overflow, _decimal) = (_plan.A, _plan.X, _plan.Y, _plan.Carry, _plan.Zero, _plan.Negative, _plan.Overflow, _plan.DecimalMode);
                /*LIVE_INIT*/
            }
            public void SeedVisual(int address, byte value)
            {
                if (!IsLive && _initialAddresses.Add(address)) _ram[address] = value;
            }
            public string ActivationBlocker => _plan.ActivationBlocker;
            public bool HasFrame => IsLive || _plan.Enabled && (!string.IsNullOrWhiteSpace(_plan.Frame) || _plan.FrameCallbacks.Length != 0 || !string.IsNullOrWhiteSpace(_plan.IrqCallback) || !string.IsNullOrWhiteSpace(_plan.NmiCallback));
            public bool HasStartup => _plan.Enabled && !string.IsNullOrWhiteSpace(_plan.Startup);
            public void Tick()
            {
                if (!_plan.Enabled) return;
                /*LIVE_TICK*/
                if (!_started)
                {
                    _started = true;
                    if (!string.IsNullOrWhiteSpace(_plan.Startup)) Invoke(_plan.Startup);
                }
                if (!string.IsNullOrWhiteSpace(_plan.Frame)) Invoke(_plan.Frame);
                foreach (string callback in _plan.FrameCallbacks) Invoke(callback);
                for (int line = 0; line < 312; line++)
                {
                    bool oldNmi = _input.NmiPending;
                    _input.AdvanceRasterLine();
                    if (!oldNmi && _input.NmiPending && !string.IsNullOrWhiteSpace(_plan.NmiCallback)) InvokeInterrupt(_plan.NmiCallback);
                    if (_input.IrqPending && !string.IsNullOrWhiteSpace(_plan.IrqCallback)) InvokeInterrupt(_plan.IrqCallback);
                }
            }
            private void InvokeInterrupt(string address)
            {
                // Only explicitly selected native callbacks with a normal return contract.
                var saved = (_a, _x, _y, _carry, _zero, _negative, _overflow, _decimal);
                try { Invoke(address); }
                finally { (_a, _x, _y, _carry, _zero, _negative, _overflow, _decimal) = saved; }
            }
            private void Invoke(string address)
            {
                switch (address.Trim().TrimStart('$').ToUpperInvariant())
                {
                    /*CASES*/
                    default: throw new InvalidOperationException("Routine is not linked: " + address);
                }
            }
        }
        """;
}
