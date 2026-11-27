using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.Export;

namespace JollyC64GameAnalyser.ViewModels
{
    public sealed partial class MainViewModel
    {
        private string? lastGeneratedProject;
        private Process? runningGame;
        public ICommand RunGameCommand { get; private set; } = null!;

        private async void RunGeneratedGame()
        {
            if (IsRunning)
                return;

            if (runningGame is not null && !runningGame.HasExited)
            {
                Status = "A generated game is already running. Close it before launching another.";
                return;
            }

            runningGame?.Dispose();
            runningGame = null;
            using var cts = new CancellationTokenSource();
            try
            {
                if (lastGeneratedProject is null || !File.Exists(lastGeneratedProject))
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Select generated game project", Filter = "C# project|*.csproj" };
                    if (dialog.ShowDialog() != true)
                        return;
                    lastGeneratedProject = dialog.FileName;
                }

                string root = Path.GetDirectoryName(lastGeneratedProject)!;
                string name = Path.GetFileNameWithoutExtension(lastGeneratedProject);
                cancellation = cts;
                IsRunning = true;
                Notify(nameof(IsRunning));
                Status = "Building " + name + "...";
                AutomaticReport += "\n" + Status;
                Notify(nameof(AutomaticReport));
                bool built = await RuntimeProject.BuildAsync(root, name, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                if (!built)
                {
                    Status = "Build failed: " + Path.Combine(root, "build.log");
                    AutomaticReport += "\n" + Status;
                    string log = Path.Combine(root, "build.log");
                    if (File.Exists(log))
                        AutomaticReport += "\n" + string.Join("\n", File.ReadLines(log).Where(line => line.Contains("error", StringComparison.OrdinalIgnoreCase)).Take(40));
                    return;
                }

                string exe = Path.Combine(root, "bin", "Debug", "net10.0-windows", name + ".exe");
                if (!File.Exists(exe))
                    throw new FileNotFoundException("Generated executable not found.", exe);
                runningGame = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false }) ?? throw new InvalidOperationException("Cannot start generated game.");
                Status = "Launched " + name + ".";
                AutomaticReport += "\n" + Status;
            }
            catch (OperationCanceledException)
            {
                Status = "Game build cancelled.";
                AutomaticReport += "\n" + Status;
            }
            catch (Exception ex)
            {
                Status = ex.Message;
                AutomaticReport += "\nLaunch failed: " + ex.Message;
            }
            finally
            {
                cancellation = null;
                IsRunning = false;
                Notify(nameof(IsRunning));
                Notify(nameof(AutomaticReport));
            }
        }
    }
}
