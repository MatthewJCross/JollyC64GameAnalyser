using Microsoft.Win32;
namespace JollyC64GameAnalyser.Services;
public sealed class DialogService
{
    public string? Open(string filter){var d=new OpenFileDialog{Filter=filter};
        return d.ShowDialog()==true?d.FileName:null;}
    public string? Save(string filter,string name){var d=new SaveFileDialog{Filter=filter,FileName=name};
        return d.ShowDialog()==true?d.FileName:null;}
}
