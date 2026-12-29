using System.IO;

namespace Turn_One_Link.Services;

/// <summary>
/// The phone display: Link's own small server on the home network, at an address and with a code that stay the
/// same from one start to the next.
/// </summary>
public sealed class PhoneLink : IDisposable
{
    // Hyper-V and WSL set whole ranges of ports aside, other ones after every restart, so a neighbour is no better.
    // These are far apart and mostly outside the ranges Windows hands out; 0 is whatever is free.
    private static readonly int[] PortsToTry = [8080, 18080, 28080, 38080, 48080, 0];

    private readonly AppSettings _settings;
    private readonly string _codePath;
    private readonly Action<string> _log;
    private readonly Func<string> _address;
    private LocalWebSocketServer? _server;

    /// <summary>It started, or a phone came or went.</summary>
    public event Action? Changed;

    public PhoneLink(AppSettings settings, string codePath, Action<string> log, Func<string>? address = null)
    {
        _settings = settings;
        _codePath = codePath;
        _log = log;
        _address = address ?? LanAddress.Find;
    }

    public static string DefaultCodePath => Path.Combine(AppPaths.DataDir, "phone-code.txt");

    public bool IsRunning => _server != null;
    public int Phones => _server?.ClientCount ?? 0;
    public string Address => $"{_address()}:{_server?.Port}";
    public string Code => _server?.Pin ?? "";

    /// <summary>What the QR code holds. The code rides in the fragment, which browsers don't send.</summary>
    public string Url => LocalWebSocketServer.DashboardUrl(_address(), _server?.Port ?? 0, Code);

    /// <summary>False when no port is free.</summary>
    public bool Start()
    {
        if (_server != null) return true;
        var code = ReadCode() ?? MakeCode();
        foreach (var port in Ports())
        {
            var server = new LocalWebSocketServer(port, code, _log);
            if (!server.TryStart())
            {
                server.Dispose();
                continue;
            }
            server.ClientCountChanged += _ => Changed?.Invoke();
            _server = server;
            if (!_settings.PhoneInUse || _settings.PhonePort != server.Port)
            {
                _settings.PhoneInUse = true;
                _settings.PhonePort = server.Port;
                _settings.Save();
            }
            Changed?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>Another code, for when the old one got around. Phones have to scan again.</summary>
    public void NewCode()
    {
        Stop();
        MakeCode();
        Start();
    }

    public void Stop()
    {
        _server?.Dispose();
        _server = null;
        Changed?.Invoke();
    }

    public void Broadcast(Func<string?> frame)
    {
        if (_server is { ClientCount: > 0 } server && frame() is { } json) server.Broadcast(json);
    }

    /// <summary>A port set by hand, or else the one that worked last time before any other.</summary>
    private IEnumerable<int> Ports()
    {
        var byHand = Environment.GetEnvironmentVariable("LOCAL_WS_PORT") ?? Environment.GetEnvironmentVariable("WEBSOCKET_PORT");
        if (int.TryParse(byHand, out var port)) return [port];
        return _settings.PhonePort is { } last ? PortsToTry.Prepend(last).Distinct() : PortsToTry;
    }

    private string? ReadCode()
    {
        try
        {
            var code = File.Exists(_codePath) ? File.ReadAllText(_codePath).Trim() : "";
            return code.Length == 6 && code.All(char.IsAsciiDigit) ? code : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private string MakeCode()
    {
        var code = LocalWebSocketServer.GeneratePin();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_codePath)!);
            File.WriteAllText(_codePath, code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* good until the next start */ }
        return code;
    }

    public void Dispose()
    {
        _server?.Dispose();
        _server = null;
    }
}
