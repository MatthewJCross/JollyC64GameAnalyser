using System.IO;
using System.IO.Compression;
using JollyC64GameAnalyser.Core.Export;

namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeGraphicsHost
{
    public static void Write(ZipArchive archive, Action<string, string> add, bool hasContract, bool hasAudio, string projectName)
    {
        foreach (string file in new[] { "Themes/ButtonTheme.xaml", "Resources/Game.ico", "Resources/Game.png" })
        {
            using var source = typeof(NativeGraphicsHost).Assembly.GetManifestResourceStream("GeneratedGame." + file) ?? throw new IOException("Missing generated game resource: " + file);
            using var destination = archive.CreateEntry(projectName + "/" + file).Open();
            source.CopyTo(destination);
        }
        string root = Path.GetDirectoryName(BundledEngine.Resolve())!;
        foreach (string file in Directory.GetFiles(root, "Jolly2DEngine.*"))
            archive.CreateEntryFromFile(file, projectName + "/Libraries/" + Path.GetFileName(file));
        foreach (string file in Directory.GetFiles(Path.Combine(root, "Rendering", "DirectX", "Shaders"), "*.cso"))
            archive.CreateEntryFromFile(file, projectName + "/Libraries/Rendering/DirectX/Shaders/" + Path.GetFileName(file));
        add("NativeHost/" + projectName + ".csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup>
                    <OutputType>WinExe</OutputType>
                    <TargetFramework>net10.0-windows</TargetFramework>
                    <UseWPF>true</UseWPF>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                    <PlatformTarget>x64</PlatformTarget>
                    <ApplicationIcon>Resources/Game.ico</ApplicationIcon>
                </PropertyGroup>
                <ItemGroup>
                    <Resource Include="Resources/Game.ico" />
                    <Resource Include="Resources/Game.png" />
                    <Reference Include="Jolly2DEngine"><HintPath>Libraries/Jolly2DEngine.dll</HintPath><Private>true</Private></Reference>
                    <PackageReference Include="NAudio" Version="3.3.0" />
                    <PackageReference Include="Vortice.Direct3D11" Version="3.8.1" />
                    <PackageReference Include="Vortice.DXGI" Version="3.8.1" />
                    <Content Include="Libraries/Rendering/DirectX/Shaders/*.cso" Link="Rendering/DirectX/Shaders/%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />
                    <Content Include="../Assets/**/*" Link="Assets/%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />
                </ItemGroup>
            </Project>
            """);
        add("NativeHost/App.xaml", """
            <Application x:Class="NativeHost.App" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" StartupUri="MainWindow.xaml" />
            """);
        add("NativeHost/App.xaml.cs", "namespace NativeHost; public partial class App : System.Windows.Application { }");
        add("NativeHost/MainWindow.xaml", """
            <Window x:Class="NativeHost.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:dx="clr-namespace:Jolly2DEngine.Rendering.DirectX;assembly=Jolly2DEngine" Title="Native graphics preview" Icon="Resources/Game.ico" Width="1000" Height="700" MinWidth="480" MinHeight="320" Background="#151B24" Foreground="#E4EAF0" WindowStyle="None" ResizeMode="CanResize" WindowStartupLocation="CenterScreen">
                <WindowChrome.WindowChrome>
                    <WindowChrome CaptionHeight="48" ResizeBorderThickness="8" GlassFrameThickness="0" />
                </WindowChrome.WindowChrome>
                <Window.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Themes/ButtonTheme.xaml" />
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </Window.Resources>
                <DockPanel>
                    <Grid DockPanel.Dock="Top" Height="48" Background="#151B24">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center" Margin="12,0,0,0">
                            <Image Source="Resources/Game.png" Width="40" Height="40" />
                            <TextBlock FontSize="28" Margin="8,0,0,0" FontWeight="Bold" VerticalAlignment="Center"><Run Text="Native graphics preview" Foreground="#60E6A0"/></TextBlock>
                        </StackPanel>
                        <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top">
                            <Button Style="{StaticResource MinimizeButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Minimize" Click="Minimize_Click" />
                            <Button x:Name="RestoreButton" Visibility="Collapsed" Style="{StaticResource RestoreButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Restore" Click="Restore_Click" />
                            <Button x:Name="MaximizeButton" Style="{StaticResource MaximizeButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Maximize" Click="Maximize_Click" />
                            <Button Style="{StaticResource CloseButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Close" Click="Close_Click" />
                        </StackPanel>
                    </Grid>
                    <StackPanel DockPanel.Dock="Top" Orientation="Horizontal"><TextBlock x:Name="ExecutionStatus" Margin="12" Text="Initialising preview" /><ComboBox x:Name="InputMode" Width="130" Margin="4" SelectedIndex="1"><ComboBoxItem Content="Keyboard" /><ComboBoxItem Content="Joystick 1" /><ComboBoxItem Content="Joystick 2" /><ComboBoxItem Content="Both ports" /></ComboBox></StackPanel>
                    <dx:DirectXControl x:Name="GameView" Margin="8,0,8,8" />
                </DockPanel>
            </Window>
            """);
        add("NativeHost/MainWindow.xaml.cs", """
            using System.Windows;
            namespace NativeHost;
            public partial class MainWindow : System.Windows.Window
            {
                private void Minimize_Click(object sender, RoutedEventArgs e)
                {
                    SystemCommands.MinimizeWindow(this);
                }
        
                private void Maximize_Click(object sender, RoutedEventArgs e)
                {
                    SystemCommands.MaximizeWindow(this);
                }
        
                private void Restore_Click(object sender, RoutedEventArgs e)
                {
                    SystemCommands.RestoreWindow(this);
                }
        
                private void Close_Click(object sender, RoutedEventArgs e)
                {
                    SystemCommands.CloseWindow(this);
                }
        
                private void MainWindow_StateChanged(object? sender, EventArgs e)
                {
                    bool maximized = WindowState == WindowState.Maximized;
                    MaximizeButton.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
                    RestoreButton.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
                }
                private PreviewGame? _game;
                private bool _closed;
                /*AUDIOFIELD*/
                public NativeInputAdapter InputAdapter { get; } = new();
                public MainWindow()
                {
                    InitializeComponent();
                    StateChanged += MainWindow_StateChanged;
                    InputAdapter.Attach(this);
                    InputMode.SelectionChanged += (_, _) => InputAdapter.Mode = InputMode.SelectedIndex;
                    InputAdapter.Mode = InputMode.SelectedIndex;
                    Loaded += async (_, _) =>
                    {
                        try
                        {
                            await GameView.WaitForReadyAsync();
                            if (_closed || _game != null) return;
                            _game = new PreviewGame(GameView, InputAdapter/*AUDIOARG*/);
                            _game.ExecutionStatusChanged += status => Dispatcher.BeginInvoke(new Action(() => ExecutionStatus.Text = status));
                            _game.ExecutionFailed += message => Dispatcher.BeginInvoke(new Action(() => { ExecutionStatus.Text = "Execution failed"; System.Windows.MessageBox.Show(message); }));
                            _game.Start();
                            /*AUDIOSTART*/
                        }
                        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message); }
                    };
                    Closed += (_, _) => { _closed = true; /*AUDIOSTOP*/ if (_game != null) { _game.Stop(); ((IDisposable)_game).Dispose(); } };
                }
            }
            """.Replace("/*AUDIOARG*/", hasAudio ? ", Audio" : "").Replace("/*AUDIOFIELD*/", hasAudio ? "public NativeAudioAdapter Audio { get; } = new();" : "").Replace("/*AUDIOSTART*/", hasAudio ? "Audio.Start();" : "").Replace("/*AUDIOSTOP*/", hasAudio ? "Audio.Dispose();" : ""));
        NativeDynamicGraphicsHost.Write(add);
        add("NativeHost/Graphics/PreviewGame.cs", PreviewSource.Replace("/*AUDIOPARAM*/", hasAudio ? ", NativeAudioAdapter audio" : "").Replace("/*AUDIOVALUE*/", hasAudio ? "audio" : "null").Replace("/*CONTRACT*/", hasContract ? ": global::INativeGraphics" : ""));
    }

    private const string PreviewSource = """
        using System.IO;
        using System.Numerics;
        using System.Text.Json;
        using Jolly2DEngine.Core;
        using Jolly2DEngine.Graphics;
        using Jolly2DEngine.Rendering.DirectX;
        namespace NativeHost;

        public sealed class PreviewGame(DirectXControl view, NativeInputAdapter input/*AUDIOPARAM*/) : JollyGame
        {
            public NativeInputAdapter InputAdapter { get; } = input;
            private DirectXJollyRenderer _renderer = null!;
            private JollySprite? _background;
            private readonly JollySprite?[] _sprites = new JollySprite?[8];
            public GraphicsAdapter Graphics { get; } = new();
            private NativeExecution? _execution;
            private DynamicScreen? _dynamic;
            public event Action<string>? ExecutionFailed;
            public event Action<string>? ExecutionStatusChanged;
            protected override void OnInitialize()
            {
                GameLoopFPS = 50;
                RenderFPS = 60;
                _renderer = new DirectXJollyRenderer(view);
                _renderer.Camera.SetVirtualResolution(384, 272);
                _renderer.Camera.Position = new Vector2(192, 136);
                string root = AppContext.BaseDirectory;
                _execution = new NativeExecution(Graphics, InputAdapter, /*AUDIOVALUE*/);
                ExecutionStatusChanged?.Invoke(_execution.HasFrame ? (_execution.IsLive ? "Experimental native execution — 50 Hz" : "Configured frame execution") : _execution.HasStartup ? "Configured startup only" : "Static preview — " + _execution.ActivationBlocker);
                string manifest = Path.Combine(root, "Assets", "Manifest.json");
                string visual = Path.Combine(root, "Assets", "VisualState.json");
                if (File.Exists(visual)) _dynamic = new DynamicScreen(visual, _execution, Graphics);
                if (!File.Exists(manifest)) return;
                using var json = JsonDocument.Parse(File.ReadAllText(manifest));
                var data = json.RootElement;
                string background = Path.Combine(root, "Assets", "Screen", "Background.png");
                if (data.GetProperty("DisplayEnabled").GetBoolean() && File.Exists(background))
                {
                    _background = _renderer.CreateSprite(_renderer.LoadTexture(background));
                    _background.X = 192; _background.Y = 136;
                    _background.Width = 320; _background.Height = 200;
                }
                foreach (var item in data.GetProperty("Sprites").EnumerateArray())
                {
                    int i = item.GetProperty("Slot").GetInt32();
                    if (i < 0 || i >= 8) continue;
                    _sprites[i] = _renderer.CreateSprite(_renderer.LoadTexture(Path.Combine(root, item.GetProperty("File").GetString()!)));
                    if (!_execution.IsLive) Graphics.Seed(i, item.GetProperty("X").GetInt32(), item.GetProperty("Y").GetInt32(), item.GetProperty("Enabled").GetBoolean(), item.GetProperty("ExpandX").GetBoolean(), item.GetProperty("ExpandY").GetBoolean());
                }
            }
            protected override void OnUpdate(JollyGameTime time)
            {
                try
                {
                    _execution?.Tick();
                    if (_execution != null && (_execution.HasFrame || _execution.HasStartup) && _dynamic != null)
                        _dynamic.Update(_renderer, ref _background, _sprites);
                }
                catch (Exception ex) { _execution = null; ExecutionFailed?.Invoke(ex.ToString()); }
                var frame = new List<JollySprite>();
                if (_background != null) frame.Add(_background);
                for (int i = 7; i >= 0; i--)
                {
                    var sprite = _sprites[i];
                    if (sprite == null || !Graphics.Enabled(i)) continue;
                    sprite.Width = Graphics.Width(i); sprite.Height = Graphics.Height(i);
                    sprite.X = Graphics.X(i) + 8 + sprite.Width / 2;
                    sprite.Y = Graphics.Y(i) - 14 + sprite.Height / 2;
                    frame.Add(sprite);
                }
                _renderer.SubmitFrame(new JollyRenderFrame(frame));
            }
        }

        // Call on the game update thread. Unsupported visual changes fail explicitly.
        public sealed class GraphicsAdapter /*CONTRACT*/
        {
            private readonly int[] _x = new int[8], _y = new int[8];
            private byte _enabled, _expandX, _expandY;
            internal byte[] Vic { get; } = new byte[64];
            private static byte Bit(byte mask, int i, bool set) => (byte)(set ? mask | (1 << i) : mask & ~(1 << i));
            public void Seed(int i, int x, int y, bool enabled, bool expandX, bool expandY)
            {
                _x[i] = x; _y[i] = y;
                _enabled = Bit(_enabled, i, enabled); _expandX = Bit(_expandX, i, expandX); _expandY = Bit(_expandY, i, expandY);
            }
            public int X(int i) => _x[i];
            public int Y(int i) => _y[i];
            public bool Enabled(int i) => (_enabled & (1 << i)) != 0;
            public int Width(int i) => (_expandX & (1 << i)) != 0 ? 48 : 24;
            public int Height(int i) => (_expandY & (1 << i)) != 0 ? 42 : 21;
            public void SetSpriteXLow(int sprite, byte value) => _x[sprite] = (_x[sprite] & 256) | value;
            public void SetSpriteY(int sprite, byte value) => _y[sprite] = value;
            public void SetSpriteXHighMask(byte value) { for (int i = 0; i < 8; i++) _x[i] = (_x[i] & 255) | (((value >> i) & 1) << 8); }
            public void SetSpriteEnableMask(byte value) => _enabled = value;
            public void SetSpriteExpandXMask(byte value) => _expandX = value;
            public void SetSpriteExpandYMask(byte value) => _expandY = value;
            private static void Unsupported() => throw new NotSupportedException("Snapshot renderer does not implement dynamic palette, mode or priority changes.");
            public void SetSpritePriorityMask(byte value) => Unsupported();
            public void SetSpriteMulticolourMask(byte value) => Vic[28] = value;
            public void SetBorderColour(byte value) => Vic[32] = (byte)(value & 15);
            public byte ReadDisplayControl() => (byte)(Vic[17] & 127);
            public void SetDisplayControl(byte value) => Vic[17] = (byte)(value & 127);
            public void SetHorizontalControl(byte value) => Vic[22] = (byte)(value & 31);
            public void SetMemoryControl(byte value) => Vic[24] = value;
            public byte ReadBorderColour() => (byte)(Vic[32] | 0xF0);
            public void SetBackgroundColour(int index, byte value) => Vic[33 + index] = value;
            public void SetSpriteSharedColour0(byte value) => Vic[37] = value;
            public void SetSpriteSharedColour1(byte value) => Vic[38] = value;
            public void SetSpriteColour(int sprite, byte value) => Vic[39 + sprite] = value;
        }
        """;
}
