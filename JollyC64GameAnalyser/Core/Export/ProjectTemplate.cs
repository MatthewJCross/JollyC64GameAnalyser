using System.IO;
using System.Security;

namespace JollyC64GameAnalyser.Core.Export;

internal static class ProjectTemplate
{
    public static void Write(string root, string name, string engine, string target)
    {
        string TitleRuns(string title)
        {
            string[] colors = { "#60E6A0", "#73A7FF", "#FFD166", "#FF7777" };
            var parts = System.Text.RegularExpressions.Regex.Matches(title, "Jolly|C64|Game|Analyser|.+?").Select(m => m.Value).ToArray();
            if (string.Concat(parts) != title || parts.Length > 4) parts = new[] { title };
            return string.Concat(parts.Select((part, index) => $"<Run Text=\"{System.Security.SecurityElement.Escape(part)}\" Foreground=\"{colors[index]}\"/>"));
        }
        void Save(string file, string content) => File.WriteAllText(Path.Combine(root, file), content.Replace("TITLE_RUNS", TitleRuns(name)).Replace("PROJECTNAME", name));
        Directory.CreateDirectory(Path.Combine(root, "Game"));
        Directory.CreateDirectory(Path.Combine(root, "Themes"));
        Directory.CreateDirectory(Path.Combine(root, "Resources"));
        foreach (string file in new[] { "Themes/ButtonTheme.xaml", "Resources/Game.ico", "Resources/Game.png" })
        {
            using Stream source = typeof(ProjectTemplate).Assembly.GetManifestResourceStream("GeneratedGame." + file) ?? throw new IOException("Missing generated game resource: " + file);
            using FileStream destination = File.Create(Path.Combine(root, file));
            source.CopyTo(destination);
        }
        string reference;
        if (Path.GetExtension(engine) == ".dll")
        {
            string libraries = Directory.CreateDirectory(Path.Combine(root, "Libraries")).FullName;
            File.Copy(engine, Path.Combine(libraries, "Jolly2DEngine.dll"));
            foreach (string companion in new[] { "Jolly2DEngine.deps.json", "Jolly2DEngine.pdb" })
            {
                string source = Path.Combine(Path.GetDirectoryName(engine)!, companion);
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(libraries, companion));
            }
            string shaders = Path.Combine(Path.GetDirectoryName(engine)!, "Rendering", "DirectX", "Shaders");
            string output = Directory.CreateDirectory(Path.Combine(libraries, "Rendering", "DirectX", "Shaders")).FullName;
            if (!Directory.Exists(shaders))
                throw new IOException("Engine DLL must be accompanied by Rendering/DirectX/Shaders.");
            foreach (string shader in Directory.GetFiles(shaders, "*.cso"))
                File.Copy(shader, Path.Combine(output, Path.GetFileName(shader)));
            reference = """
<Reference Include="Jolly2DEngine"><HintPath>Libraries/Jolly2DEngine.dll</HintPath><Private>true</Private></Reference>
<PackageReference Include="NAudio" Version="3.3.0" />
<PackageReference Include="Vortice.Direct3D11" Version="3.8.1" />
<PackageReference Include="Vortice.DXGI" Version="3.8.1" />
<Content Include="Libraries/Rendering/DirectX/Shaders/*.cso" Link="Rendering/DirectX/Shaders/%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" />
""";
        }
        else
        {
            reference = "<ProjectReference Include=\"" + SecurityElement.Escape(Path.GetRelativePath(target, Path.GetFullPath(engine))) + "\" />";
        }
        Save(name + ".slnx", "<Solution><Project Path=\"PROJECTNAME.csproj\" /></Solution>");
        Save(name + ".csproj", """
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
        ENGINEPATH
        <Resource Include="Resources/Game.ico" />
        <Resource Include="Resources/Game.png" />
        <Content Include="Assets/**/*" CopyToOutputDirectory="PreserveNewest" />
    </ItemGroup>
</Project>
""".Replace("ENGINEPATH", reference));
        Save("App.xaml", """
<Application x:Class="PROJECTNAME.App" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" StartupUri="MainWindow.xaml" />
""");
        Save("App.xaml.cs", "namespace PROJECTNAME;\npublic partial class App : System.Windows.Application { }\n");
        Save("MainWindow.xaml", """
<Window x:Class="PROJECTNAME.MainWindow" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:dx="clr-namespace:Jolly2DEngine.Rendering.DirectX;assembly=Jolly2DEngine" Title="PROJECTNAME" Icon="Resources/Game.ico" Width="1000" Height="700" MinWidth="480" MinHeight="320" Background="#151B24" Foreground="#E4EAF0" WindowStyle="None" ResizeMode="CanResize" WindowStartupLocation="CenterScreen">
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
                <TextBlock FontSize="28" Margin="8,0,0,0" FontWeight="Bold" VerticalAlignment="Center">TITLE_RUNS</TextBlock>
            </StackPanel>
            <StackPanel Grid.Column="1" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Top">
                <Button Style="{StaticResource MinimizeButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Minimize" Click="Minimize_Click" />
                <Button x:Name="RestoreButton" Visibility="Collapsed" Style="{StaticResource RestoreButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Restore" Click="Restore_Click" />
                <Button x:Name="MaximizeButton" Style="{StaticResource MaximizeButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Maximize" Click="Maximize_Click" />
                <Button Style="{StaticResource CloseButtonStyle}" WindowChrome.IsHitTestVisibleInChrome="True" ToolTip="Close" Click="Close_Click" />
            </StackPanel>
        </Grid>
        <dx:DirectXControl x:Name="GameView" Margin="8,0,8,8" />
    </DockPanel>
</Window>
""");
        Save("MainWindow.xaml.cs", """
using Jolly2DEngine.Rendering.DirectX;
using PROJECTNAME.Game;
using System.Windows;
using System.Windows.Input;

namespace PROJECTNAME
{
    public partial class MainWindow : Window
    {
        private PROJECTNAMEGame? _game;
        private bool _closed;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;
            StateChanged += MainWindow_StateChanged;
        }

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

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_game != null || _closed)
            {
                return;
            }

            await GameView.WaitForReadyAsync();
            if (_closed || _game != null)
            {
                return;
            }

            _game = new PROJECTNAMEGame(GameView);
            _game.Input.Attach(this);
            _game.Start();
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            _closed = true;
            if (_game != null)
            {
                _game.Input.Detach(this);
                _game.Stop();
                ((IDisposable)_game).Dispose();
                _game = null;
            }
        }
    }
}
""");
        Save("Game/" + name + "Game.cs", """
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows.Input;
using Jolly2DEngine.Core;
using Jolly2DEngine.Graphics;
using Jolly2DEngine.Rendering.DirectX;
namespace PROJECTNAME.Game;
public sealed class PROJECTNAMEGame(DirectXControl view) : JollyGame
{
    private DirectXJollyRenderer _renderer = null!;
    private readonly List<(AtlasDefinition Atlas, JollySprite Sprite)> _sprites = [];
    private int _index;
    private int _requested;
    private double _elapsed;
    private bool _leftHeld;
    private bool _rightHeld;
    public void Move(int direction) => Interlocked.Add(ref _requested, direction);
    protected override void OnInitialize()
    {
        GameLoopFPS = 50;
        RenderFPS = 50;
        _renderer = new DirectXJollyRenderer(view);
        _renderer.Camera.SetVirtualResolution(640, 480);
        _renderer.Camera.Position = new Vector2(320, 240);
        string folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Textures");
        var atlases = JsonSerializer.Deserialize<AtlasDefinition[]>(File.ReadAllText(Path.Combine(folder, "atlases.json"))) ?? [];
        foreach (var atlas in atlases)
        {
            var sprite = _renderer.CreateSprite(_renderer.LoadTexture(Path.Combine(folder, atlas.File)));
            sprite.X = 320;
            sprite.Y = 240;
            _sprites.Add((atlas, sprite));
        }
    }
    protected override void OnUpdate(JollyGameTime time)
    {
        if (_sprites.Count == 0)
            return;
        bool left = Input.IsKeyDown(Key.Left);
        bool right = Input.IsKeyDown(Key.Right);
        int delta = Interlocked.Exchange(ref _requested, 0) + (right && !_rightHeld ? 1 : 0) - (left && !_leftHeld ? 1 : 0);
        _leftHeld = left;
        _rightHeld = right;
        if (delta != 0)
        {
            _index = ((_index + delta) % _sprites.Count + _sprites.Count) % _sprites.Count;
            _elapsed = 0;
        }
        var (atlas, sprite) = _sprites[_index];
        _elapsed += time.DeltaSeconds;
        int index = atlas.FramesPerSecond > 0 ? (int)(_elapsed * atlas.FramesPerSecond % atlas.Frames.Length) : 0;
        var frame = atlas.Frames[index];
        sprite.SourceX = (float)frame.X / atlas.Width;
        sprite.SourceY = (float)frame.Y / atlas.Height;
        sprite.SourceWidth = (float)frame.Width / atlas.Width;
        sprite.SourceHeight = (float)frame.Height / atlas.Height;
        if (atlas.FramesPerSecond <= 0)
        {
            sprite.SourceX = 0;
            sprite.SourceY = 0;
            sprite.SourceWidth = 1;
            sprite.SourceHeight = 1;
        }
        float width = atlas.FramesPerSecond > 0 ? frame.Width : atlas.Width;
        float height = atlas.FramesPerSecond > 0 ? frame.Height : atlas.Height;
        float scale = Math.Min(560 / width, 400 / height);
        sprite.Width = width * scale;
        sprite.Height = height * scale;
        _renderer.SubmitFrame(new JollyRenderFrame(new List<JollySprite> { sprite }));
    }
    private sealed record AtlasFrame(int Address, int X, int Y, int Width, int Height);
    private sealed record AtlasDefinition(string Name, string File, int Width, int Height, double FramesPerSecond, AtlasFrame[] Frames);
}
""");
        Save("Game/AssetLibrary.cs", """
using System.IO;
using System.Text.Json;
using Jolly2DEngine.Graphics;
using Jolly2DEngine.World;
namespace PROJECTNAME;
public static class AssetLibrary
{
    public static string Root => Path.Combine(AppContext.BaseDirectory, "Assets");
    public static T[] LoadRecords<T>(int index) => JsonSerializer.Deserialize<T[]>(File.ReadAllText(Path.Combine(Root, "Data", $"Records_{index}.json"))) ?? [];
    public static JollyTileMap LoadMap(int index, Func<string, JollyTexture> loadTexture)
    {
        var data = JsonSerializer.Deserialize<MapData>(File.ReadAllText(Path.Combine(Root, "Data", $"Screen_{index}_map.json"))) ?? throw new InvalidDataException("Missing map.");
        var map = new JollyTileMap(data.Columns, data.Rows, data.TileSize, data.TileSize);
        map.SetTexture(loadTexture(Path.Combine(Root, "Textures", data.Texture)));
        for (int y = 0; y < data.Rows; y++)
        for (int x = 0; x < data.Columns; x++)
            map.SetTile(x, y, data.Tiles[y * data.Columns + x]);
        return map;
    }
    private sealed record MapData(int Columns, int Rows, int TileSize, string Texture, int[] Tiles);
}
""");
        Save("Game/GameEntity.cs", """
using System.Numerics;
namespace PROJECTNAME;
public class GameEntity
{
    public Vector2 Position { get; set; }
    public Vector2 Velocity { get; set; }
    public bool Active { get; set; } = true;
    public virtual void Update(float seconds)
    {
        if (Active) Position += Velocity * seconds;
    }
}
public sealed class GameWorld
{
    public List<GameEntity> Entities { get; } = [];
    public void Update(float seconds)
    {
        foreach (var entity in Entities.ToArray()) entity.Update(seconds);
    }
}
""");
        Save("README.md", "# PROJECTNAME\n\nGenerated asset preview. Open the solution in Visual Studio 2026. Includes the bundled Jolly2DEngine DLL and shaders. NuGet restores the required packages. Use left/right arrow keys to browse atlases and animations. Audio assets are exported but not played by the preview. Gameplay and SID synthesis are not generated. See Assets/manifest.json for source addresses.\n");
    }
}
