using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.Export;
using JollyC64GameAnalyser.Services;

namespace JollyC64GameAnalyser.ViewModels;

public sealed partial class MainViewModel
{
    public bool UpdateProjectAssets { get; set; }
    public string ProjectName { get; set; } = "JollyC64Game";
    public string ProjectScale { get; set; } = "4";
    public string ProjectAudioFolder { get; set; } = "";
    public string ProjectProfile { get; set; } = JsonSerializer.Serialize(new ExportProfile([]), ProjectExporter.JsonOptions);
    public ICommand GenerateProjectCommand { get; private set; } = null!;
    public ICommand LoadProjectProfileCommand { get; private set; } = null!;
    public ICommand SaveProjectProfileCommand { get; private set; } = null!;

    public ICommand ValidateProfileCommand { get; private set; } = null!;

    private void InitialiseProject(DialogService dialogs)
    {
        InitialiseProjectTools(dialogs);
        ValidateProfileCommand = Guard(() =>
        {
            var profile = ReadExportProfile();
            ProjectExporter.ValidateProfile(Memory, profile);
            Status = $"Profile valid: {profile.Ranges.Length} ranges, {profile.Records?.Length ?? 0} record templates, {profile.Maps?.Length ?? 0} maps. Verify overlapping ranges manually.";
        });
        LoadProjectProfileCommand = Guard(() =>
        {
            if (dialogs.Open("JSON|*.json") is not string path) return;
            ProjectProfile = File.ReadAllText(path);
            Notify(nameof(ProjectProfile));
        });
        SaveProjectProfileCommand = Guard(() =>
        {
            if (dialogs.Save("JSON|*.json", "export-profile.json") is string path) File.WriteAllText(path, ProjectProfile);
        });
        GenerateProjectCommand = Guard(() =>
        {
            var profile = JsonSerializer.Deserialize<ExportProfile>(ProjectProfile, ProjectExporter.JsonOptions) ?? throw new ArgumentException("Missing profile.");
            ProjectExporter.ValidateProfile(Memory, profile);
            string engine = BundledEngine.Resolve();
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Choose parent directory for generated project" };
            if (folder.ShowDialog() != true) return;
            ProjectExporter.Generate(Memory, profile, ProjectName, folder.FolderName, engine, int.Parse(ProjectScale), ProjectAudioFolder, UpdateProjectAssets);
            lastGeneratedProject = Path.Combine(folder.FolderName, ProjectName, ProjectName + ".csproj");
            Status = "Generated " + Path.Combine(folder.FolderName, ProjectName);
        });
    }
}
