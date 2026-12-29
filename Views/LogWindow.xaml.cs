using System.Windows;
using Turn_One_Link.Services;

namespace Turn_One_Link.Views;

public partial class LogWindow : Window
{
    private readonly ActivityLog _log;

    public LogWindow(ActivityLog log)
    {
        InitializeComponent();
        _log = log;
        SourceInitialized += (_, _) => WindowLook.Apply(this);
        Lines.Text = string.Join(Environment.NewLine, log.Lines);
        Loaded += (_, _) => Lines.ScrollToEnd();
        log.Added += OnAdded;
        Closed += (_, _) => log.Added -= OnAdded;
    }

    private void OnAdded(string line) => Dispatcher.InvokeAsync(() =>
    {
        var isAtEnd = Lines.VerticalOffset + Lines.ViewportHeight >= Lines.ExtentHeight - 1;
        Lines.AppendText(Environment.NewLine + line);
        if (isAtEnd) Lines.ScrollToEnd();
    });

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        // Something else can be holding the clipboard.
        try { System.Windows.Clipboard.SetText(DiagnosticsBundle.Redact(string.Join(Environment.NewLine, _log.Lines))); }
        catch (System.Runtime.InteropServices.COMException) { }
    }
}
