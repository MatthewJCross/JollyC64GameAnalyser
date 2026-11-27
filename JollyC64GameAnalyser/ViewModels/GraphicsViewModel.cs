using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Graphics;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed class GraphicsViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    void Notify(string name)=>PropertyChanged?.Invoke(this,new(name));
    readonly Func<byte[]> memory;
    readonly Func<bool> running;
    public GraphicsMode[] Modes {get;}=Enum.GetValues<GraphicsMode>();
    public int[] Colours {get;}=Enumerable.Range(0,16).ToArray();
    public int[] ZoomLevels {get;}=[1,2,3,4,6,8];
    public GraphicsMode Mode {get;
        set;}
    public string Address {get;
        set;}="2000";
    public string Screen {get;
        set;}="0400";
    public string Colour {get;
        set;}="D800";
    public int Background {get;
        set;}=0;
    public int Foreground {get;
        set;}=1;
    public int Multi1 {get;
        set;}=2;
    public int Multi2 {get;
        set;}=3;
    public bool Transparent {get;
        set;}=true;
    public bool AutoRefresh {get;
        set;}=true;
    int zoom=3;
    public int Zoom {get=>zoom;
        set{zoom=value;
            Notify(nameof(DisplayWidth));
            Notify(nameof(DisplayHeight));}}
    public BitmapSource? Preview {get;
        private set;}
    public double DisplayWidth=> (Preview?.PixelWidth??0)*Zoom;
    public double DisplayHeight=> (Preview?.PixelHeight??0)*Zoom;
    public string Report {get;
        private set;}="";
    public ICommand RefreshCommand {get;}
    public ICommand ExportCommand {get;}
    public GraphicsViewModel(Func<byte[]> memory,Func<bool> running,DialogService dialogs)
    {
        this.memory=memory;
        this.running=running;
        RefreshCommand=new RelayCommand(()=>Refresh());
        ExportCommand=new RelayCommand(()=>{if(running())return;try{if(!Refresh()||Preview==null)return;if(dialogs.Save("PNG (*.png)|*.png","graphics.png") is string path){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(Preview));using var stream=File.Create(path);encoder.Save(stream);Report="Saved "+path;Notify(nameof(Report));}}catch(Exception ex){Report=ex.Message;Notify(nameof(Report));}});
    }
    static int Hex(string s)=>Convert.ToUInt16(s.Trim().TrimStart('$'),16);
    public bool Refresh(bool completedExecution=false)
    {
        if(running()&&!completedExecution)return false;
        try{bool bitmap=Mode is GraphicsMode.Bitmap or GraphicsMode.MulticolourBitmap;
            var image=VicGraphics.Render(memory(),Mode,Hex(Address),bitmap?Hex(Screen):0,Mode==GraphicsMode.MulticolourBitmap?Hex(Colour):0,Background,Foreground,Multi1,Multi2,Transparent);
            Preview=BitmapSource.Create(image.Width,image.Height,96,96,PixelFormats.Bgra32,null,image.Bgra,image.Width*4);
            Preview.Freeze();
            Report=$"{Mode}: {image.Width} × {image.Height} pixels at ${Hex(Address):X4}";
            return true;}
        catch(Exception ex){Preview=null;
            Report=ex.Message;
            return false;}
        finally{Notify(nameof(Preview));
            Notify(nameof(DisplayWidth));
            Notify(nameof(DisplayHeight));
            Notify(nameof(Report));}
    }
}
