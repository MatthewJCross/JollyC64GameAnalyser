using System.Windows;
using System.Windows.Controls;
using JollyC64GameAnalyser.Core.NativeConversion;

namespace JollyC64GameAnalyser.Services;

internal static class NativeProjectNameDialog
{
    public static string? Ask(string suggested)
    {
        var window = new Window { Title = "Generate native project", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Application.Current.MainWindow };
        var panel = new StackPanel { Margin = new Thickness(16) };
        var input = new TextBox { Text = suggested, Margin = new Thickness(0, 8, 0, 8) };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Generate", IsDefault = true, MinWidth = 90, Margin = new Thickness(4) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        void Update() { ok.IsEnabled = NativeProjectName.IsValid(input.Text); message.Text = ok.IsEnabled ? input.Text + ".slnx" : "Enter a valid C# identifier and Windows filename (up to 80 characters)."; }
        input.TextChanged += (_, _) => Update();
        ok.Click += (_, _) => window.DialogResult = true;
        panel.Children.Add(new TextBlock { Text = "Project name" }); panel.Children.Add(input); panel.Children.Add(message);
        buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons); window.Content = panel;
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); }; Update();
        return window.ShowDialog() == true ? input.Text : null;
    }
}
