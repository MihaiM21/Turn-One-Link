using System.IO;
using FluentAssertions;
using Turn_One_Link.Services;
using Xunit;

namespace Turn_One_Link.Tests.App;

public class AppTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "build_installer.ps1"))) dir = dir.Parent;
        return dir.FullName;
    }

    /// <summary>The installer deletes its folder when it runs again, and so does uninstalling: laps must never be in there.</summary>
    [Fact]
    public void Nothing_Is_Kept_In_The_Folder_The_Installer_Empties()
    {
        File.ReadAllText(Path.Combine(Repo(), "build_installer.ps1")).Should().Contain($"\"--packId\", \"{AppPaths.InstallFolder}\"");
        File.ReadAllText(Path.Combine(Repo(), "Services", "AppPaths.cs"))
            .Split('"').Where(s => s.StartsWith("TurnOneLink")).Should().BeEquivalentTo("TurnOneLinkApp", "TurnOneLink", "TurnOneLinkData");
        AppPaths.DataFolder.Should().NotBe(AppPaths.InstallFolder);
    }

    [Fact]
    public void Release_Builds_Talk_To_The_Public_Hub()
    {
        var hub = File.ReadAllText(Path.Combine(Repo(), "Services", "Hub.cs"));
        var release = hub[hub.IndexOf("#else", StringComparison.Ordinal)..hub.IndexOf("#endif", StringComparison.Ordinal)];
        release.Should().Contain("https://backend.turnonehub.com/api").And.Contain("\"https://turnonehub.com\"").And.NotContain("dev").And.NotContain("t1f1.com");
    }

    [Fact]
    public void Session_Logs_Are_Trimmed_To_The_Newest_That_Fit()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            for (var i = 0; i < 4; i++)
            {
                var file = Path.Combine(dir, $"{i}.jsonl");
                File.WriteAllBytes(file, new byte[1000]);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-i));
            }
            File.SetLastWriteTimeUtc(Path.Combine(dir, "1.jsonl"), DateTime.UtcNow.AddDays(-40));

            SessionLoggingService.RunRetentionCleanup(dir, 2_500);

            Directory.GetFiles(dir).Select(Path.GetFileName).Should().BeEquivalentTo("0.jsonl", "2.jsonl");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_Second_Copy_Asks_The_First_To_Come_Forward()
    {
        var name = $"T1LinkTest{Guid.NewGuid():N}";
        using var asked = new ManualResetEventSlim();
        using var first = SingleInstance.TryClaim(name, TimeSpan.Zero);
        first!.OnAskedToShow(asked.Set);

        SingleInstance? second = null;
        var other = new Thread(() => second = SingleInstance.TryClaim(name, TimeSpan.Zero)); // a mutex belongs to a thread
        other.Start();
        other.Join();

        second.Should().BeNull();
        asked.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
    }

    [Theory]
    [InlineData("AC2-Win64-Shipping", "Assetto Corsa Competizione")]
    [InlineData("iracingsim64dx11", "iRacing")]
    [InlineData("F1_25", "F1 25")]
    [InlineData("iRacingUI", null)]
    [InlineData("explorer", null)]
    public void A_Sim_Is_Known_By_Its_Process(string process, string? game) =>
        ConnectionService.FindSim(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "svchost", process }).Should().Be(game);

    [Fact]
    public void The_Phone_Keeps_Its_Address_And_Code_And_Finds_A_Free_Port()
    {
        var code = Path.Combine(Path.GetTempPath(), "t1-phone-tests", Guid.NewGuid().ToString("N"), "code.txt");
        using var taken = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, 0);
        taken.Start();
        var settings = new AppSettings { PhonePort = ((System.Net.IPEndPoint)taken.LocalEndpoint).Port };
        AppSettings.IsReadOnly = true; // a Debug build shares its folder with the developer's own Link
        try
        {
            using var phone = new PhoneLink(settings, code, _ => { }, () => "192.168.1.20");
            phone.Start().Should().BeTrue();
            settings.PhonePort.Should().NotBe(((System.Net.IPEndPoint)taken.LocalEndpoint).Port);
            phone.Address.Should().Be($"192.168.1.20:{settings.PhonePort}");
            var (first, address) = (phone.Code, phone.Address);
            phone.Stop();

            using var again = new PhoneLink(settings, code, _ => { }, () => "192.168.1.20");
            again.Start().Should().BeTrue();
            (again.Code, again.Address).Should().Be((first, address));
            again.Url.Should().EndWith($"#pin={first}");

            again.NewCode();
            again.Code.Should().NotBe(first).And.HaveLength(6);
            again.Address.Should().Be(address);
        }
        finally
        {
            AppSettings.IsReadOnly = false;
            Directory.Delete(Path.GetDirectoryName(code)!, true);
        }
    }

    [Fact]
    public void The_Log_Keeps_Its_Last_Lines_And_Starts_A_New_File_When_It_Is_Long()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "log.txt");
        var log = new ActivityLog(path);
        for (var i = 0; i < 520; i++) log.Add($"line {i}");
        log.Lines.Should().HaveCount(500);
        log.Lines[^1].Should().EndWith("line 519");
        File.ReadAllLines(path).Should().HaveCount(520);

        File.WriteAllBytes(path, new byte[6 * 1024 * 1024]);
        new ActivityLog(path).Add("after");
        File.ReadAllLines(path).Should().ContainSingle().Which.Should().EndWith("after");
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Theory]
    [InlineData(false, TrayIcon.Dot.None)]
    [InlineData(true, TrayIcon.Dot.None)]
    [InlineData(true, TrayIcon.Dot.Attention)]
    [InlineData(false, TrayIcon.Dot.Update)]
    public void The_Tray_Icon_Looks_Different_In_Every_State(bool isRecording, TrayIcon.Dot dot)
    {
        using var picture = TrayIcon.Draw(isRecording, dot, onLight: false);
        var one = picture.GetPixel(27, 6);
        (one.R > 200 && one.G < 60).Should().Be(isRecording, "the 1 of the logo is red only while recording");
        var corner = picture.GetPixel(25, 25);
        var expected = dot switch { TrayIcon.Dot.Attention => 0xFFC61A, TrayIcon.Dot.Update => 0xFFFFFF, _ => -1 };
        if (expected >= 0) (corner.ToArgb() & 0xFFFFFF).Should().Be(expected);
    }

    [Fact]
    public void The_Address_For_The_Phone_Is_The_Home_Network_Not_The_Vpn()
    {
        LanAddress.Pick([
            new("NordLynx WireGuard Tunnel", true, true, true, "10.5.0.2"),
            new("vEthernet (WSL) Hyper-V Virtual Ethernet Adapter", true, true, true, "172.20.0.1"),
            new("Ethernet 2 Realtek", true, true, false, "192.168.56.1"),
            new("Wi-Fi Intel", true, true, true, "192.168.1.23"),
            new("Ethernet Intel", false, true, true, "192.168.1.9"),
            new("Wi-Fi 2", true, true, true, "169.254.10.1"),
        ]).Should().Be("192.168.1.23");
        LanAddress.Pick([]).Should().BeNull();
    }
}
