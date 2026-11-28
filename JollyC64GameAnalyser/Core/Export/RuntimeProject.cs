using System.IO;
using System.Text.Json;
using System.Diagnostics;

namespace JollyC64GameAnalyser.Core.Export;

public sealed record RuntimeSeed(byte[] Memory, ushort Entry, byte[] Basic, byte[] Kernal, byte[] Character, byte[]? Program = null, byte[]? Disk = null);

internal static class RuntimeProject
{
    private static readonly string[] TemplateFiles = { "Cpu6502.cs", "InstructionSet.cs", "InterruptTypeEnum.cs", "NmosArithmetic.cs", "Bus.cs", "C64Hardware.cs", "SidCapture.cs", "RuntimeMachine.cs", "RuntimeSid.cs", "C64Startup.cs", "RuntimeSettings.cs", "VirtualDisk.cs" };

    public static string[] MissingTemplates()
    {
        var names = typeof(RuntimeProject).Assembly.GetManifestResourceNames();
        return TemplateFiles.Where(file => !names.Contains(file == "NmosArithmetic.cs" ? file : "Runtime." + file)).ToArray();
    }

    public static void Write(string root, string name, RuntimeSeed seed, global::JollyC64GameAnalyser.Core.Tracing.RuntimeTrace trace)
    {
        string data = Directory.CreateDirectory(Path.Combine(root, "Assets", "Data", "Runtime")).FullName;
        File.WriteAllBytes(Path.Combine(data, "ram.bin"), seed.Memory);
        if (seed.Disk is not null) File.WriteAllBytes(Path.Combine(data, "disk.d64"), seed.Disk);
        if (seed.Program is not null) File.WriteAllBytes(Path.Combine(data, "program.prg"), seed.Program);
        File.WriteAllBytes(Path.Combine(data, "basic.bin"), seed.Basic);
        File.WriteAllBytes(Path.Combine(data, "kernal.bin"), seed.Kernal);
        File.WriteAllBytes(Path.Combine(data, "character.bin"), seed.Character);
        File.WriteAllText(Path.Combine(data, "entry.txt"), seed.Entry.ToString());
        long port1 = 0;
        long port2 = 0;
        foreach (var reference in trace.BankReferences)
        {
            var key = reference.Key;
            if (key.PcBank != "RAM" || key.Bank != "CIA1" || key.Kind != "Read")
            {
                continue;
            }
            if ((key.Address & 15) == 1) port1 += reference.Value;
            if ((key.Address & 15) == 0) port2 += reference.Value;
        }
        string detectedPort = port1 > 0 && port1 / 4.0 > port2 ? "1" : "2";
        File.WriteAllText(Path.Combine(data, "input-settings.json"), JsonSerializer.Serialize(new { JoystickPort = detectedPort, InterpreterOnly = false, Port1Reads = port1, Port2Reads = port2 }));
        string folder = Directory.CreateDirectory(Path.Combine(root, "Game", "Runtime")).FullName;
        foreach (string file in TemplateFiles)
        {
            using var stream = typeof(RuntimeProject).Assembly.GetManifestResourceStream(file == "NmosArithmetic.cs" ? file : "Runtime." + file) ?? throw new InvalidOperationException("Missing runtime template: " + file);
            using var reader = new StreamReader(stream);
            File.WriteAllText(Path.Combine(folder, file), reader.ReadToEnd().Replace("JollyC64GameAnalyser.Core", name + ".RuntimeCore").Replace("PROJECTNAME", name));
        }
        File.WriteAllText(Path.Combine(root, "Game", "GameAssetReader.cs"), AssetReaderSource.Replace("PROJECTNAME", name));
        string library = Path.Combine(root, "Game", "AssetLibrary.cs");
        File.WriteAllText(library, File.ReadAllText(library)
            .Replace("File.ReadAllText(Path.Combine(Root,", "Game.GameAssetReader.ReadText(Path.Combine(")
            .Replace("Func<string, JollyTexture> loadTexture", "Func<byte[], JollyTexture> loadTexture")
            .Replace("loadTexture(Path.Combine(Root, \"Textures\", data.Texture))", "loadTexture(Game.GameAssetReader.ReadBytes(Path.Combine(\"Textures\", data.Texture)))"));
        string game = Path.Combine(root, "Game", name + "Game.cs");
        string source = File.ReadAllText(game);
        source = source.Replace("private DirectXJollyRenderer _renderer", "private int _paused;\n    public bool Paused => System.Threading.Volatile.Read(ref _paused) != 0;\n    public void TogglePause() => System.Threading.Interlocked.Exchange(ref _paused, Paused ? 0 : 1);\n    private double _frameDebt;\n    private byte _pendingJoystick;\n    private ulong _pendingMatrix;\n    private RuntimeMachine? _machine;\n    private JollySprite? _screen;\n    private JollyTexture? _screenTexture;\n    private DirectXJollyRenderer _renderer");
        source = source.Replace("GameLoopFPS = 50;", "GameLoopFPS = RuntimeSettings.HostFps;");
        source = source.Replace("RenderFPS = 50;", "RenderFPS = RuntimeSettings.HostFps;");
        source = source.Replace("_renderer.Camera.SetVirtualResolution(640, 480);", "_renderer.Camera.ClearVirtualResolution();");
        source = source.Replace("string folder = Path.Combine", "_machine = new RuntimeMachine();\n        _screenTexture = _renderer.CreateTextureFromBgraPixels(RuntimeMachine.Width, RuntimeMachine.Height, _machine.Pixels);\n        _screen = _renderer.CreateSprite(_screenTexture);\n        _screen.X = 320;\n        _screen.Y = 240;\n        _screen.Width = 768;\n        _screen.Height = 544;\n        if (_machine is not null) return;\n        string folder = Path.Combine");
        int atlasStart = source.IndexOf("        if (_machine is not null) return;", StringComparison.Ordinal);
        int updateStart = source.IndexOf("    protected override void OnUpdate", StringComparison.Ordinal);
        if (atlasStart < 0 || updateStart <= atlasStart)
            throw new InvalidOperationException("Runtime initialization template mismatch.");
        source = source[..atlasStart] + "    }\n" + source[updateStart..];
        source = source.Replace("if (_sprites.Count == 0)", "if (_machine is not null && _screen is not null && _screenTexture is not null)\n        {\n            var (joystick, matrix) = HostInput.Read();\n            int fps = RuntimeSettings.HostFps;\n            GameLoopFPS = fps;\n            RenderFPS = fps;\n            bool paused = Paused;\n            _machine.SetPaused(paused);\n            if (paused)\n            {\n                _pendingJoystick = 0;\n                _pendingMatrix = 0;\n                _frameDebt = 0;\n                _renderer.SubmitFrame(new JollyRenderFrame(new List<JollySprite> { _screen }));\n                return;\n            }\n            _pendingJoystick |= joystick;\n            _pendingMatrix |= matrix;\n            _frameDebt += 50.0 / fps;\n            bool updated = _frameDebt >= 1.0 - 1e-9;\n            if (updated)\n            {\n                _frameDebt -= 1.0;\n                _machine.Frame((byte)(joystick | _pendingJoystick), matrix | _pendingMatrix);\n                _pendingJoystick = 0;\n                _pendingMatrix = 0;\n            }\n            _renderer.SetLogicalResolution(768, 544);\n            if (updated) _renderer.UpdateTextureFromBgraPixels(_screenTexture, _machine.Pixels);\n            _renderer.SubmitFrame(new JollyRenderFrame(new List<JollySprite> { _screen }));\n            _machine.SignalStartup();\n            return;\n        }\n        if (_sprites.Count == 0)");
        source = source.Replace("    private sealed record AtlasFrame", "    public void CloseRuntime() => _machine?.Dispose();\n    public static class HostInput\n    {\n        [System.Runtime.InteropServices.DllImport(\"user32.dll\")]\n        private static extern short GetAsyncKeyState(int key);\n        [System.Runtime.InteropServices.DllImport(\"user32.dll\")]\n        private static extern IntPtr GetForegroundWindow();\n        [System.Runtime.InteropServices.DllImport(\"user32.dll\")]\n        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);\n        private static readonly object Sync = new();\n        private static readonly HashSet<int> Held = new();\n        private static readonly HashSet<int> Pending = new();\n        public static void Attach(System.Windows.Window window)\n        {\n            window.AddHandler(System.Windows.UIElement.PreviewKeyDownEvent, new KeyEventHandler((sender, e) => Change(e, true)), true);\n            window.AddHandler(System.Windows.UIElement.PreviewKeyUpEvent, new KeyEventHandler((sender, e) => Change(e, false)), true);\n            window.Deactivated += (sender, e) => { lock (Sync) { Held.Clear(); Pending.Clear(); } };\n        }\n        private static void Change(KeyEventArgs e, bool pressed)\n        {\n            int key = KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);\n            lock (Sync)\n            {\n                if (pressed) { Held.Add(key); Pending.Add(key); }\n                else Held.Remove(key);\n            }\n            if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0 && (key is 13 or 32 or 37 or 38 or 39 or 40 || (key != 0 && Array.IndexOf(Keys, key) >= 0) || key is 113 or 115 or 117 or 119))\n                e.Handled = true;\n        }\n        private static bool Down(int key) => key != 0 && (Held.Contains(key) || Pending.Contains(key) || (GetAsyncKeyState(key) & 0x8000) != 0);\n        private static readonly int[] Keys = { 8, 13, 39, 118, 112, 114, 116, 40, 51, 87, 65, 52, 90, 83, 69, 160, 53, 82, 68, 54, 67, 70, 84, 88, 55, 89, 71, 56, 66, 72, 85, 86, 57, 73, 74, 48, 77, 75, 79, 78, 187, 80, 76, 189, 190, 186, 219, 188, 220, 221, 222, 36, 161, 191, 192, 111, 49, 0, 17, 50, 32, 18, 81, 27 };\n        public static (byte Joystick, ulong Matrix) Read()\n        {\n            GetWindowThreadProcessId(GetForegroundWindow(), out uint processId);\n            if (processId != (uint)Environment.ProcessId)\n                return (0, 0);\n            lock (Sync)\n            {\n            byte joystick = (byte)((Down(38) ? 1 : 0) | (Down(40) ? 2 : 0) | (Down(37) ? 4 : 0) | (Down(39) ? 8 : 0) | (Down(32) ? 16 : 0));\n            ulong matrix = 0;\n            for (int i = 0; i < Keys.Length; i++)\n                if ((RuntimeSettings.InputMode == \"keyboard\" || Keys[i] is not (32 or 39 or 40)) && Down(Keys[i]))\n                    matrix |= 1UL << i;\n            // Even function keys are shifted odd function keys on the C64.\n            if (Down(113)) matrix |= (1UL << 4) | (1UL << 15);\n            if (Down(115)) matrix |= (1UL << 5) | (1UL << 15);\n            if (Down(117)) matrix |= (1UL << 6) | (1UL << 15);\n            if (Down(119)) matrix |= (1UL << 3) | (1UL << 15);\n            Pending.Clear();\n            return (RuntimeSettings.InputMode == \"keyboard\" ? (byte)0 : joystick, RuntimeSettings.InputMode == \"joystick\" ? 0UL : matrix);\n            }\n        }\n    }\n    private sealed record AtlasFrame");
        File.WriteAllText(game, source);
        File.WriteAllText(Path.Combine(root, "App.xaml.cs"), "namespace PROJECTNAME;\npublic partial class App : System.Windows.Application\n{\n    protected override void OnStartup(System.Windows.StartupEventArgs e)\n    {\n        if (System.Environment.GetEnvironmentVariable(\"JOLLY_HEADLESS\") != \"1\")\n        {\n            base.OnStartup(e);\n            return;\n        }\n        StartupUri = null;\n        System.Environment.SetEnvironmentVariable(\"JOLLY_DISABLE_AUDIO\", \"1\");\n        System.Environment.SetEnvironmentVariable(\"JOLLY_INTERPRETER_ONLY\", \"1\");\n        using var machine = new Game.RuntimeMachine();\n        int start = int.TryParse(System.Environment.GetEnvironmentVariable(\"JOLLY_START_FRAME\"), out int frame) ? frame : 100;\n        for (int i = 0; i < 1000 && !machine.Stopped; i++)\n        {\n            machine.Frame(i >= start && i < start + 10 ? (byte)1 : (byte)0);\n        }\n        System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, \"runtime-headless.log\"), $\"Stopped={machine.Stopped}; startFrame={start}\");\n        Shutdown(machine.Stopped ? 1 : 0);\n    }\n}\n" .Replace("PROJECTNAME", name));
        string window = Path.Combine(root, "MainWindow.xaml.cs");
        string windowSource = File.ReadAllText(window);
        windowSource = windowSource.Replace("_game.Input.Attach(this);", "_game.Input.Attach(this);\n            " + name + "Game.HostInput.Attach(this);");
        windowSource = windowSource.Replace("_game.Stop();", "_game.Stop();\n                _game.CloseRuntime();");
        windowSource = windowSource.Replace("InitializeComponent();", "InitializeComponent();\n            UpdateRuntimeSettings();\n            RuntimeVolumeSlider.Value = RuntimeSettings.Volume * 100;\n            RuntimeFpsCombo.ItemsSource = new[] { 50, 60, 100, 120 };\n            RuntimeFpsCombo.SelectedItem = RuntimeSettings.HostFps;\n            PreviewKeyDown += RuntimePause_KeyDown;");
        windowSource = windowSource.Replace("        private void MainWindow_Closed", "\n        private void UpdateRuntimeSettings()\n        {\n            RuntimeModeButton.Content = \"Input: \" + RuntimeSettings.InputMode;\n            RuntimePortButton.Content = \"Joystick: \" + RuntimeSettings.JoystickPort;\n            RuntimeCpuButton.Content = RuntimeSettings.InterpreterOnly ? \"CPU: Interpreter\" : \"CPU: Hybrid\";\n        }\n\n        private void RuntimePause_KeyDown(object sender, KeyEventArgs e)\n        {\n            if (e.Key == Key.F9)\n            {\n                e.Handled = true;\n                if (!e.IsRepeat) RuntimePause_Click(sender, e);\n            }\n        }\n\n        private void RuntimePause_Click(object sender, RoutedEventArgs e)\n        {\n            if (_game is null) return;\n            _game.TogglePause();\n            RuntimePauseButton.Content = _game.Paused ? \"Resume\" : \"Pause\";\n        }\n\n        private void RuntimeMode_Click(object sender, RoutedEventArgs e)\n        {\n            RuntimeSettings.CycleInputMode();\n            UpdateRuntimeSettings();\n        }\n\n        private void RuntimeFps_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)\n        {\n            if (IsLoaded && RuntimeFpsCombo.SelectedItem is int fps)\n                RuntimeSettings.SetHostFps(fps);\n        }\n\n        private void RuntimeVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)\n        {\n            if (IsLoaded) RuntimeSettings.SetVolume(e.NewValue / 100);\n        }\n\n        private void RuntimePort_Click(object sender, RoutedEventArgs e)\n        {\n            RuntimeSettings.CyclePort();\n            UpdateRuntimeSettings();\n        }\n\n        private void RuntimeCpu_Click(object sender, RoutedEventArgs e)\n        {\n            RuntimeSettings.ToggleInterpreter();\n            UpdateRuntimeSettings();\n        }\n\n        private void MainWindow_Closed");
        File.WriteAllText(window, windowSource);
        string xaml = Path.Combine(root, "MainWindow.xaml");
        string xamlSource = File.ReadAllText(xaml).Replace("WindowChrome.IsHitTestVisibleInChrome=\"True\"", "WindowChrome.IsHitTestVisibleInChrome=\"True\" Focusable=\"False\"");
        const string gameViewMarker = "        <dx:DirectXControl x:Name=\"GameView\"";
        int gameViewIndex = xamlSource.IndexOf(gameViewMarker, StringComparison.Ordinal);
        if (gameViewIndex < 0 || xamlSource.IndexOf(gameViewMarker, gameViewIndex + gameViewMarker.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("Runtime XAML template mismatch: expected one GameView control.");
        xamlSource = xamlSource.Insert(gameViewIndex, "        <StackPanel DockPanel.Dock=\"Top\" Orientation=\"Horizontal\" Background=\"#151B24\">\n            <Button x:Name=\"RuntimePauseButton\" Content=\"Pause\" ToolTip=\"Pause / Resume (F9)\" Click=\"RuntimePause_Click\" Focusable=\"False\" Margin=\"8,4\" Padding=\"10,4\" />\n            <Button x:Name=\"RuntimePortButton\" Click=\"RuntimePort_Click\" Focusable=\"False\" Margin=\"8,4\" Padding=\"10,4\" />\n            <Button x:Name=\"RuntimeCpuButton\" Click=\"RuntimeCpu_Click\" Focusable=\"False\" Margin=\"8,4\" Padding=\"10,4\" />\n            <Button x:Name=\"RuntimeModeButton\" Click=\"RuntimeMode_Click\" Focusable=\"False\" Margin=\"8,4\" Padding=\"10,4\" />\n            <TextBlock Text=\"Host FPS\" VerticalAlignment=\"Center\" Margin=\"8,0,4,0\" />\n            <ComboBox x:Name=\"RuntimeFpsCombo\" Width=\"72\" Focusable=\"False\" VerticalAlignment=\"Center\" SelectionChanged=\"RuntimeFps_Changed\" />\n            <TextBlock Text=\"Volume\" VerticalAlignment=\"Center\" Margin=\"8,0,4,0\" />\n            <Slider x:Name=\"RuntimeVolumeSlider\" Minimum=\"0\" Maximum=\"100\" Width=\"100\" Focusable=\"False\" VerticalAlignment=\"Center\" ValueChanged=\"RuntimeVolume_Changed\" />\n        </StackPanel>\n");
        var document = System.Xml.Linq.XDocument.Parse(xamlSource);
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (string control in new[] { "RuntimePauseButton", "RuntimePortButton", "RuntimeCpuButton", "RuntimeModeButton", "RuntimeFpsCombo", "RuntimeVolumeSlider" })
            if (document.Descendants().Count(element => (string?)element.Attribute(x + "Name") == control) != 1)
                throw new InvalidOperationException("Runtime XAML template mismatch: " + control);
        File.WriteAllText(xaml, xamlSource);

        File.WriteAllText(Path.Combine(root, "README.md"), "# " + name + "\n\nExperimental runtime enabled. Arrow keys and Space drive the configured joystick port. Local ROM copies are required; do not redistribute without permission. Game assets are stored in Assets/GameAssets.bin (ZIP format); analysis reports remain separate. Pause or resume using the toolbar or F9. Frame rendering and timing are approximate; approximate scanline rendering and live SID audio; keyboard matrix supported.\n" + "\n## Runtime input settings (v50.6)\nUse the Joystick button to cycle port 1, port 2 and both. Use the CPU button to toggle interpreter/hybrid execution. Changes apply at the next emulated frame and persist in LocalAppData under the generated assembly name. Environment variables override saved settings at startup; subsequent button changes take effect immediately. Generated defaults are inferred from observed RAM-code CIA1 port reads (a heuristic, not proof of joystick use); ambiguous traces default to port 2. Beamrider defaults to port 1 based on its runtime log.\n");
    }

    public static async Task<bool> BuildAsync(string root, string name, CancellationToken token)
    {
        var info = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        info.ArgumentList.Add("build");
        info.ArgumentList.Add(name + ".csproj");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Cannot start dotnet.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); throw; }
        File.WriteAllText(Path.Combine(root, "build.log"), await output + "\n" + await errors);
        File.WriteAllText(Path.Combine(root, "validation.json"), JsonSerializer.Serialize(new { BuildPassed = process.ExitCode == 0, process.ExitCode, StartupTested = false }, ProjectExporter.JsonOptions));
        return process.ExitCode == 0;
    }
    public static async Task<bool> SmokeAsync(string root, string name, CancellationToken token)
    {
        string marker = Path.Combine(root, ".startup-" + Guid.NewGuid().ToString("N"));
        string exe = Path.Combine(root, "bin", "Debug", "net10.0-windows", name + ".exe");
        var info = new ProcessStartInfo(exe) { WorkingDirectory = root, UseShellExecute = false };
        info.Environment["JOLLY_STARTUP_MARKER"] = marker;
        bool passed = false;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Cannot start generated game.");
        try
        {
            for (int i = 0; i < 100; i++)
            {
                token.ThrowIfCancellationRequested();
                if (File.Exists(marker)) { passed = true; break; }
                if (process.HasExited) break;
                await Task.Delay(200, token);
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.CloseMainWindow();
                using var timeout = new CancellationTokenSource(2000);
                try { await process.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); }
            }
            File.Delete(marker);
            File.WriteAllText(Path.Combine(root, "validation.json"), JsonSerializer.Serialize(new { BuildPassed = true, StartupTested = true, FirstFrameSubmitted = passed }, ProjectExporter.JsonOptions));
        }
        return passed;
    }
    private const string AssetReaderSource = """
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PROJECTNAME.Game
{
    public static class GameAssetReader
    {
        private static string PackagePath => Path.Combine(AppContext.BaseDirectory, "Assets", "GameAssets.bin");

        public static bool Exists(string name)
        {
            using var archive = ZipFile.OpenRead(PackagePath);
            return archive.GetEntry(name.Replace('\\', '/')) is not null;
        }

        public static byte[] ReadBytes(string name)
        {
            using var archive = ZipFile.OpenRead(PackagePath);
            var entry = archive.GetEntry(name.Replace('\\', '/')) ?? throw new FileNotFoundException("Missing packaged asset: " + name);
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        public static string ReadText(string name)
        {
            using var reader = new StreamReader(new MemoryStream(ReadBytes(name)), Encoding.UTF8, true);
            return reader.ReadToEnd();
        }
    }
}
""";
}
