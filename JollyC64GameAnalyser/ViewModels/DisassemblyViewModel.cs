using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Disassembly;
using JollyC64GameAnalyser.Models.Disassembly;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed class DisassemblyViewModel : INotifyPropertyChanged
{
    readonly Func<byte[]> memory;
     readonly Func<ushort?> pc;
     ushort start=0x820;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Address {get;
        set;}="0820";
    public ObservableCollection<DisassemblyLine> Lines {get;}=new();
    public DisassemblyLine? Selected {get;
        set;}
    public ICommand GoCommand {get;} public ICommand PcCommand {get;} public ICommand FollowCommand {get;} public ICommand ExportCommand {get;}
    public DisassemblyViewModel(Func<byte[]> memory,Func<ushort?> pc,DialogService dialogs,Action<string> status)
    {
        this.memory=memory;
        this.pc=pc;
        ICommand Guard(Action action)=>new RelayCommand(()=>{try{action();}catch(Exception ex){status(ex.Message);}});
        GoCommand=Guard(()=>Navigate(Convert.ToUInt16(Address.Trim().TrimStart('$'),16)));
        PcCommand=Guard(()=>Navigate(pc()??throw new InvalidOperationException("Set CPU PC first.")));
        FollowCommand=Guard(()=>Navigate(Selected?.Target??throw new InvalidOperationException("Select a direct branch, JMP or JSR.")));
        ExportCommand=Guard(()=>{if(dialogs.Save("Assembly listing (*.asm)|*.asm","disassembly.asm") is string p)File.WriteAllLines(p,Lines.Select(l=>l.Assembly));});
    }
    public void Navigate(ushort address){start=address;
        Address=address.ToString("X4");
        PropertyChanged?.Invoke(this,new(nameof(Address)));
        Refresh();}
    public void Refresh(){Lines.Clear();
        foreach(var line in Disassembler.DecodeRange(memory(),start,128,pc()))Lines.Add(line);}
}
