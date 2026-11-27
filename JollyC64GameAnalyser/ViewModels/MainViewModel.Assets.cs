using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    public string AssetStart {get;
        set;}="0800";
     public string AssetEnd {get;
        set;}="FFFF";
    public int TileWidth {get;
        set;}=32;
     public int TileHeight {get;
        set;}=16;
     public int TileStride {get;
        set;}=8;
     public int TileBits {get;
        set;}=2;
     public bool TileLowFirst {get;
        set;}
    public string RunMarker {get;
        set;}="CF";
     public int RunLimit {get;
        set;}=65536;
    public List<AssetEvidence> AssetCandidates {get;
        private set;}=new();
     public AssetEvidence? SelectedAsset {get;
        set;}
    public ICommand ScanAssetsCommand {get;
        private set;}=null!;
     public ICommand NavigateAssetCommand {get;
        private set;}=null!;
     public ICommand ExportTilesCommand {get;
        private set;}=null!;
     public ICommand ExportRunsCommand {get;
        private set;}=null!;
    public bool SymbolicAssembly {get;
        set;}=true;
    public ICommand AddDiscoveredAssetCommand { get; private set; } = null!;
    void InitialiseAssets(DialogService dialogs){
        ScanAssetsCommand=Guard(()=>{AssetCandidates=AssetEvidenceScanner.Scan(Memory,Parse(AssetStart),Parse(AssetEnd),runtime,bus?.Hardware);Notify(nameof(AssetCandidates));Status=$"{AssetCandidates.Count} candidates (VIC and heuristic evidence).";});
        AddDiscoveredAssetCommand = Guard(() =>
        {
            var selected = SelectedAsset ?? throw new InvalidOperationException("Select an asset candidate first.");
            var range = AssetEvidenceScanner.ToRange(selected.Candidate);
            var profile = ReadExportProfile();
            if (profile.Ranges.Any(r => string.Equals(r.Name, range.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Asset already exists in profile: " + range.Name);
            UpdateExportProfile(profile with { Ranges = profile.Ranges.Append(range).ToArray() });
            Status = "Added " + range.Name + "; verify colours and asset boundaries before export.";
        });
        NavigateAssetCommand=Guard(()=>{if(SelectedAsset is not null){ShowPage(SelectedAsset.Candidate.Address);Disassembly.Navigate((ushort)SelectedAsset.Candidate.Address);}});
        ExportTilesCommand=Guard(()=>{var tiles=AssetDiscovery.Tiles(Memory,Parse(AssetStart),TileWidth,TileHeight,TileStride,TileBits,TileLowFirst);if(dialogs.Save("JSON|*.json","tiles.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(new {Width=TileWidth,Height=TileHeight,Start=Parse(AssetStart),Bits=TileBits,Stride=TileStride,Tiles=tiles},new JsonSerializerOptions{WriteIndented=true}));});
        ExportRunsCommand=Guard(()=>{int s=Parse(AssetStart),e=Parse(AssetEnd);var bytes=AssetDiscovery.DecodeRuns(Memory,s,e-s+1,Convert.ToByte(RunMarker.Trim().TrimStart('$'),16),RunLimit);if(dialogs.Save("Binary|*.bin","decoded.bin") is string p)File.WriteAllBytes(p,bytes);Status=$"Decoded {bytes.Length} bytes using marker/count/value format.";});
    }
    void ClearAssets(){AssetCandidates=new();
        SelectedAsset=null;
        Notify(nameof(AssetCandidates));
        Notify(nameof(SelectedAsset));}
}
