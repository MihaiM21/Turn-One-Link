using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Turn_One_Link.Views;

/// <summary>Asks Windows for a dark frame, and on Windows 11 for round corners. Older ones ignore what they don't know.</summary>
public static class WindowLook
{
    private const int DarkMode = 20, Corners = 33, EdgeColour = 34;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        Set(DarkMode, 1);
        Set(Corners, 2);
        Set(EdgeColour, 0x28292A); // #2A2928, blue first

        void Set(int attribute, int value) => _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }
}
