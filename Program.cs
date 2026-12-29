using Sentry;
using Velopack;

namespace Turn_One_Link;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: handles Velopack's install / update / uninstall hooks and may exit the process.
        VelopackApp.Build()
            // Recorded laps stay for a later install; the sign-in doesn't.
            .OnBeforeUninstallFastCallback(_ =>
            {
                Services.SecureTokenStore.Clear();
                Services.Autostart.Set(false);
            })
            .Run();

        using var _ = CrashReporting.Init();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
