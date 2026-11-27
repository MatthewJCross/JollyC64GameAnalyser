using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.Export;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Services;

namespace JollyC64GameAnalyser.ViewModels;

public sealed partial class MainViewModel
{
    public string AssetName { get; set; } = "Asset";
    public string AssetKind { get; set; } = "sprite";
    public string AssetAddress { get; set; } = "3000";
    public int AssetCount { get; set; } = 1;
    public double AssetFps { get; set; }
    public string AssetOrder { get; set; } = "";
    public ICommand AddRangeCommand { get; private set; } = null!;
    public ICommand RemoveRangeCommand { get; private set; } = null!;
    public ICommand AddScreenCommand { get; private set; } = null!;
    public ICommand AddRecordsCommand { get; private set; } = null!;
    public ICommand StartSidCommand { get; private set; } = null!;
    public ICommand StopSidCommand { get; private set; } = null!;
    public ICommand SaveSidCommand { get; private set; } = null!;
    public ICommand PreviewSidCommand { get; private set; } = null!;
    private SidCapture? lastCapture;
    private global::JollyC64GameAnalyser.Core.Hardware.C64Hardware? recordingHardware;
    private System.Media.SoundPlayer? sidPlayer;
    private ExportProfile ReadExportProfile() => JsonSerializer.Deserialize<ExportProfile>(ProjectProfile, ProjectExporter.JsonOptions) ?? throw new ArgumentException("Missing profile.");
    private void UpdateExportProfile(ExportProfile profile)
    {
        ProjectProfile = JsonSerializer.Serialize(profile, ProjectExporter.JsonOptions);
        Notify(nameof(ProjectProfile));
    }
    private void InitialiseProjectTools(DialogService dialogs)
    {
        AddRangeCommand = Guard(() =>
        {
            var profile = ReadExportProfile();
            var order = string.IsNullOrWhiteSpace(AssetOrder) ? null : AssetOrder.Split(',').Select(int.Parse).ToArray();
            var range = new AssetRange(AssetName, AssetKind, Convert.ToInt32(AssetAddress.TrimStart('$'), 16), AssetCount, FramesPerSecond: AssetFps, FrameOrder: order);
            UpdateExportProfile(profile with { Ranges = profile.Ranges.Where(r => !string.Equals(r.Name, AssetName, StringComparison.OrdinalIgnoreCase)).Append(range).ToArray() });
        });
        RemoveRangeCommand = Guard(() =>
        {
            var profile = ReadExportProfile();
            UpdateExportProfile(profile with { Ranges = profile.Ranges.Where(r => !string.Equals(r.Name, AssetName, StringComparison.OrdinalIgnoreCase)).ToArray() });
        });
        AddRecordsCommand = Guard(() =>
        {
            var profile = ReadExportProfile();
            var template = JsonSerializer.Deserialize<ExtractionTemplate>(ExtractionDefinition, ProjectExporter.JsonOptions) ?? throw new ArgumentException("Missing record template.");
            StructuredExtraction.Extract(Memory, template);
            UpdateExportProfile(profile with { Records = (profile.Records ?? []).Append(template).ToArray() });
        });
        AddScreenCommand = Guard(() =>
        {
            var h = bus?.Hardware ?? throw new InvalidOperationException("Hardware mode required.");
            int pins = h.Cia2.Read(0, true) | ~h.Cia2.Read(2, true);
            int bank = (~pins & 3) * 16384;
            int screen = bank + (h.Vic[24] >> 4) * 1024;
            int chars = bank + ((h.Vic[24] >> 1) & 7) * 2048;
            if ((h.Vic[17] & 32) != 0) throw new InvalidOperationException("Bitmap mode is not a character map.");
            var map = MapExport.Extract(Memory, screen, 40, 25, chars, h.Colour);
            var profile = ReadExportProfile();
            UpdateExportProfile(profile with { Maps = (profile.Maps ?? []).Append(map).ToArray() });
            Status = $"Screen ${screen:X4}, characters ${chars:X4}, sprite pointers ${screen + 1016:X4}. Character ROM windows require separate extraction.";
        });
        StartSidCommand = Guard(() =>
        {
            recordingHardware = bus?.Hardware ?? throw new InvalidOperationException("Hardware mode required.");
            recordingHardware.StartCapture();
            Status = "SID recording started. Run CPU, pause, then stop recording.";
        });
        StopSidCommand = Guard(() =>
        {
            lastCapture = (recordingHardware ?? throw new InvalidOperationException("Start recording first.")).StopCapture();
            recordingHardware = null;
            Status = $"Captured {lastCapture.Writes.Count} SID writes.";
        });
        SaveSidCommand = Guard(() =>
        {
            var capture = lastCapture ?? throw new InvalidOperationException("No capture.");
            if (dialogs.Save("WAV|*.wav", "sound.wav") is not string path) return;
            capture.SaveWave(path);
            File.WriteAllText(Path.ChangeExtension(path, ".sid.json"), JsonSerializer.Serialize(capture, ProjectExporter.JsonOptions));
            ProjectAudioFolder = Path.GetDirectoryName(path) ?? "";
            Notify(nameof(ProjectAudioFolder));
        });
        PreviewSidCommand = Guard(() =>
        {
            var capture = lastCapture ?? throw new InvalidOperationException("No capture.");
            string path = Path.Combine(Path.GetTempPath(), "JollySidPreview.wav");
            sidPlayer?.Dispose();
            capture.SaveWave(path);
            sidPlayer = new System.Media.SoundPlayer(path);
            sidPlayer.Play();
        });
    }
}
