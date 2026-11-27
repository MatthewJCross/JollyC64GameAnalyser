using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Analysers;
using JollyC64GameAnalyser.Analysers.JetSetWilly;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Models.Games;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class GameAnalyserViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public IGameAnalyser[] Analysers { get; } = GameAnalyserRegistry.Create();
    public IGameAnalyser SelectedAnalyser { get;
         set; }
    public string Start { get;
         set; } = "9807";
    public string End { get;
         set; } = "FFFF";
    public ObservableCollection<GameRoom> Rooms { get; } = new();
    GameRoom? selected;
    public GameRoom? Selected { get => selected;
         set { selected = value;
             PropertyChanged?.Invoke(this,new(nameof(Selected)));
             PropertyChanged?.Invoke(this,new(nameof(Details)));
             RefreshPreview(); } }
    public string Details => Selected is not GameRoom r ? "Select a room." : $"{r.Name}\nCandidate exits: {r.ExitHex}\nMetadata (96 bytes):\n{r.MetadataHex}\n\nRaw tile codes:\n" + string.Join("\n",r.Tiles.Select(row => string.Concat(row))) + "\n\nRaw record:\n" + r.RawHex;
    public ICommand DetectCommand { get; }
    public ICommand ExtractCommand { get; }
    public ICommand NavigateCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand RawCommand { get; }
    public GameAnalyserViewModel(Func<byte[]> memory, Func<bool> busy, Action<int> navigate, DialogService dialogs, Action<string> status)
    {
        SelectedAnalyser = Analysers[0];
        InitialisePreview(dialogs, status);
        ICommand Guard(Action a) => new RelayCommand(() => { try { if(busy()) { status("Pause CPU execution first."); return; } a(); } catch(Exception ex) { status(ex.Message); } });
        DetectCommand = Guard(() => status(SelectedAnalyser.Detect(memory()) ? "Selected analyser signature found in memory." : "Known signature not found. Unpack the game or load a snapshot first."));
        ExtractCommand = Guard(() => { var rooms = SelectedAnalyser.Extract(memory(), Convert.ToUInt16(Start.Trim().TrimStart('$'),16), Convert.ToUInt16(End.Trim().TrimStart('$'),16), out var report); Clear(); foreach(var r in rooms) Rooms.Add(r); Selected = Rooms.FirstOrDefault(); status(report); });
        NavigateCommand = Guard(() => navigate((Selected ?? throw new InvalidOperationException("Select a room.")).Address));
        ExportCommand = Guard(() => { if(Rooms.Count == 0) throw new InvalidOperationException("Extract rooms first."); if(dialogs.Save("JSON (*.json)|*.json","rooms.json") is string p) File.WriteAllText(p,JsonSerializer.Serialize(new { FormatVersion=1, Notes="Experimental room interpretation; exit bytes and tile semantics unverified.", Rooms },new JsonSerializerOptions{WriteIndented=true})); });
        RawCommand = Guard(() => { var r=Selected ?? throw new InvalidOperationException("Select a room."); if(dialogs.Save("Binary (*.bin)|*.bin",$"room-{r.Address:X4}.bin") is string p) File.WriteAllBytes(p,Convert.FromHexString(r.RawHex)); });
    }
    public void Clear() { Selected=null;
         Rooms.Clear(); }
}
