using System.Diagnostics;

namespace Turn_One_Link.Services;

public static class Browser
{
    /// <summary>Opens a page in the driver's own browser. Without one nothing happens.</summary>
    public static void Open(Uri page)
    {
        try { Process.Start(new ProcessStartInfo { FileName = page.AbsoluteUri, UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
