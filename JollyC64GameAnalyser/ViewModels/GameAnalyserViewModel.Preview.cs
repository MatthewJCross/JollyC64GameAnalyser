using System.IO;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Graphics;
using JollyC64GameAnalyser.Models.Games;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class GameAnalyserViewModel
{
    public int[] TileSizes { get; } = [8,32];
    private int tileSize=32;
    public int TileSize { get=>tileSize;
         set {tileSize=value;
             RefreshPreview();} }
    public string Colours { get;
         set; } = "0 7 2 6";
    public string Patterns { get;
         set; } = "";
    public int TileX { get;
         set; }
    public int TileY { get;
         set; }
    public string TileInfo { get;
         private set; } = "";
    public string PreviewStatus { get;
         private set; } = "";
    public BitmapSource? Preview { get;
         private set; }
    public ICommand RefreshPreviewCommand { get;
         private set; } = null!;
    public ICommand InspectCommand { get;
         private set; } = null!;
    public ICommand PreviousCommand { get;
         private set; } = null!;
    public ICommand NextCommand { get;
         private set; } = null!;
    public ICommand PngCommand { get;
         private set; } = null!;
    public ICommand MapCommand { get;
         private set; } = null!;
    public ICommand BatchCommand { get;
         private set; } = null!;
    private void Notify(string name)=>PropertyChanged?.Invoke(this,new(name));
    private (int[],byte[]?) Settings()=> (Colours.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray(),string.IsNullOrWhiteSpace(Patterns)?null:Convert.FromHexString(string.Concat(Patterns.Where(c=>!char.IsWhiteSpace(c)))));
    private BitmapSource Render(GameRoom r,bool atlas=false){var (c,p)=Settings();
        var image=RoomGraphics.Render(r,TileSize,c,p,atlas);
        var b=BitmapSource.Create(image.Width,image.Height,96,96,PixelFormats.Bgra32,null,image.Bgra,image.Width*4);
        b.Freeze();
        return b;}
    private void RefreshPreview(){try{Preview=Selected is null?null:Render(Selected);
            PreviewStatus=Selected is null?"Select a room.":"Experimental geometry; colours and patterns are user-selected.";}catch(Exception e){Preview=null;
            PreviewStatus=e.Message;} Notify(nameof(Preview));
        Notify(nameof(PreviewStatus));
        TileInfo="";
        Notify(nameof(TileInfo));}
    private static void SavePng(BitmapSource b,string path){var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(b));
        using var stream=File.Create(path);
        encoder.Save(stream);}
    private void ExportMap(GameRoom r,string path){var atlas=Path.GetFileNameWithoutExtension(path)+"-atlas.png";
        SavePng(Render(r,true),Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,atlas));
        var definitions=Enumerable.Range(0,4).ToDictionary(i=>i,i=>new {Solid=false,Hazard=false,ConveyorSpeed=0,FrameCount=1,StartFrame=i,FramesPerSecond=1,Loop=true});
        File.WriteAllText(path,JsonSerializer.Serialize(new {Width=32,Height=16,TileSize,Atlas=atlas,Cells=r.Tiles,Definitions=definitions,Room=r.Name,Exits=new Dictionary<string,string>(),Layers=new Dictionary<string,int[][]>(),Objects=Array.Empty<object>(),SourceAddress=r.AddressHex,r.CandidateExitBytes,r.RawHex,Notes="Experimental geometry; collision, objects and exits not verified."},new JsonSerializerOptions{WriteIndented=true}));}
    private void InitialisePreview(DialogService dialogs,Action<string> status){
        ICommand Guard(Action action)=>new RelayCommand(()=>{try{action();}catch(Exception e){status(e.Message);}});
        GameRoom Room()=>Selected??throw new InvalidOperationException("Select a room.");
        RefreshPreviewCommand=Guard(RefreshPreview);
        InspectCommand=Guard(()=>{var r=Room();if(TileX<0||TileX>=32||TileY<0||TileY>=16)throw new ArgumentException("Coordinates outside room.");TileInfo=$"({TileX}, {TileY}) = {r.Tiles[TileY][TileX]}; raw offset ${32+TileY*8+TileX/4:X2}";Notify(nameof(TileInfo));});
        PreviousCommand=Guard(()=>{int i=Rooms.IndexOf(Room());if(i>0)Selected=Rooms[i-1];});
        NextCommand=Guard(()=>{int i=Rooms.IndexOf(Room());if(i+1<Rooms.Count)Selected=Rooms[i+1];});
        PngCommand=Guard(()=>{var r=Room();if(dialogs.Save("PNG (*.png)|*.png",$"room-{r.Address:X4}.png") is string p)SavePng(Render(r),p);});
        MapCommand=Guard(()=>{var r=Room();if(dialogs.Save("JSON (*.json)|*.json",$"room-{r.Address:X4}.json") is string p)ExportMap(r,p);});
        BatchCommand=Guard(()=>{if(Rooms.Count==0)throw new InvalidOperationException("Extract rooms first.");var d=new Microsoft.Win32.OpenFolderDialog();if(d.ShowDialog()!=true)return;foreach(var r in Rooms){var stem=Path.Combine(d.FolderName,$"room-{r.Address:X4}");ExportMap(r,stem+".json");SavePng(Render(r),stem+".png");}status($"Exported {Rooms.Count} candidate rooms.");});
    }
}
