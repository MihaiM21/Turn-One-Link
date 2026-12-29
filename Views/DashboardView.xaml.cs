using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Turn_One_Link.Services;
using Turn_One_Link.Services.Now;
using UserControl = System.Windows.Controls.UserControl;

namespace Turn_One_Link.Views;

/// <summary>What Link is doing, the last sessions and the phone. It decides nothing: <see cref="NowText"/> does.</summary>
public partial class DashboardView : UserControl
{
    /// <summary>A row of the last sessions. No page: it isn't on Turn One.</summary>
    public sealed record SessionRow(string Title, string Detail, string Best, string Status, Uri? Page)
    {
        public bool CanOpen => Page != null;
    }

    private readonly PhoneLink _phone;
    private NoticeKey _noticeKey;
    private string? _drawnUrl;

    public event Action<NoticeKey>? NoticePressed;

    public DashboardView(PhoneLink phone)
    {
        InitializeComponent();
        _phone = phone;
        ShowPhone();
    }

    public void Show(NowText now, SessionView? session, bool isLive)
    {
        NowTitle.Text = now.Title;
        NowDetail.Text = now.Text;
        LiveText.Visibility = VisibleIf(isLive);

        if (!now.Settings.SequenceEqual(GameSettings.ItemsSource as IEnumerable<GameSetting> ?? [])) GameSettings.ItemsSource = now.Settings;
        GameSettings.Visibility = VisibleIf(now.Settings.Count > 0);

        Bars.Visibility = VisibleIf(session != null);
        Bars.Show(session);
        LapsLine.Visibility = VisibleIf(now.Laps != null);
        LapsText.Text = now.Laps ?? "";
        BestText.Text = session?.BestMs is { } best ? $"Best {Names.LapTime(best)}" : "";
        System.Windows.Automation.AutomationProperties.SetName(Bars, $"{now.Laps} {BestText.Text}".Trim());

        NoticeBox.Visibility = VisibleIf(now.Notice != null);
        if (now.Notice is not { } notice) return;
        NoticeMark.Visibility = VisibleIf(!notice.IsCalm);
        NoticeTitle.Text = notice.Title;
        NoticeText.Text = notice.Text;
        NoticeButton.Visibility = VisibleIf(notice.Key != NoticeKey.None);
        if (_noticeKey == notice.Key) return;
        _noticeKey = notice.Key;
        NoticeButton.Style = (Style)FindResource(notice.Key == NoticeKey.SignIn ? "MainKey" : "Key");
        NoticeButton.Content = notice.Key switch
        {
            NoticeKey.SignIn => "Sign in",
            NoticeKey.Download => "Get it",
            NoticeKey.Restart => "Restart now",
            NoticeKey.Report => "Report it",
            _ => "",
        };
    }

    public void ShowSessions(IReadOnlyList<SessionRow> rows)
    {
        SessionList.ItemsSource = rows;
        SessionsBox.Visibility = VisibleIf(rows.Count > 0);
    }

    // ── The phone ─────────────────────────────────────────────────────────────

    public void ShowPhone()
    {
        var isOpen = CodePanel.Visibility == Visibility.Visible;
        CodeButton.Content = isOpen ? "Hide code" : "Show code";
        PhoneText.Text = _phone.Phones switch
        {
            1 => "1 phone is showing it now.",
            > 1 and var n => $"{n} phones are showing it now.",
            _ => isOpen ? "Scan it on the same Wi-Fi." : "The gap to your best lap, live.",
        };
        if (!isOpen || !_phone.IsRunning) return;
        PhoneAddress.Text = _phone.Address;
        PhoneCode.Text = _phone.Code.Insert(3, " ");
        if (_drawnUrl == _phone.Url) return;
        _drawnUrl = _phone.Url;
        CodeImage.Source = Draw(_drawnUrl);
    }

    private void CodeButton_Click(object sender, RoutedEventArgs e)
    {
        var open = CodePanel.Visibility != Visibility.Visible;
        if (open && !_phone.Start())
        {
            PhoneText.Text = "Windows has no free port for it right now. Restart your PC and try again.";
            return;
        }
        CodePanel.Visibility = VisibleIf(open);
        ShowPhone();
    }

    private void NewCode_Click(object sender, RoutedEventArgs e) => _phone.NewCode();

    private static BitmapImage Draw(string text)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(new QRCoder.PngByteQRCode(data).GetGraphic(8, drawQuietZones: false));
        image.EndInit();
        image.Freeze();
        return image;
    }

    // ── What is pressed ───────────────────────────────────────────────────────

    private void NoticeButton_Click(object sender, RoutedEventArgs e) => NoticePressed?.Invoke(_noticeKey);

    private void AllLaps_Click(object sender, RoutedEventArgs e) => Browser.Open(Hub.SessionsPage);

    private void Session_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Uri page) Browser.Open(page);
    }

    private static Visibility VisibleIf(bool isVisible) => isVisible ? Visibility.Visible : Visibility.Collapsed;
}
