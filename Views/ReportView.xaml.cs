using System.IO;
using System.Windows;
using Turn_One_Link.Services;
using UserControl = System.Windows.Controls.UserControl;

namespace Turn_One_Link.Views;

/// <summary>Makes the file for a problem report and says where to send it (LF-18).</summary>
public partial class ReportView : UserControl
{
    private readonly Func<string> _state;
    private string? _file;

    /// <param name="state">What Link is doing right now, for the top of the report.</param>
    public ReportView(Func<string> state)
    {
        InitializeComponent();
        _state = state;
    }

    private async void Make_Click(object sender, RoutedEventArgs e)
    {
        MakeButton.IsEnabled = false;
        var withLaps = LapsSwitch.IsChecked == true;
        var state = _state();
        try
        {
            _file = await Task.Run(() => DiagnosticsBundle.Create(AppPaths.DataDir, Path.Combine(AppPaths.DataDir, "reports"), withLaps, state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Heading.Text = "The file couldn’t be made";
            Body.Text = $"{ex.Message} Try again, or write to us on Discord without it.";
            MakeButton.IsEnabled = true;
            DiscordButton.Style = (Style)FindResource("Key");
            DiscordButton.Margin = new Thickness(8, 0, 0, 0);
            DiscordButton.Visibility = Visibility.Visible;
            return;
        }

        Heading.Text = "The file is ready";
        Body.Text = "It’s selected in the folder that just opened. Send it to us on Discord, in #link-beta, with a line about what happened.";
        LapsSetting.Visibility = Visibility.Collapsed;
        MakeButton.Visibility = Visibility.Collapsed;
        DiscordButton.Visibility = ShowButton.Visibility = Visibility.Visible;
        ShowFile();
    }

    private void ShowFile()
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_file}\"")?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private void Show_Click(object sender, RoutedEventArgs e) => ShowFile();

    private void Discord_Click(object sender, RoutedEventArgs e) => Browser.Open(Hub.Discord);
}
