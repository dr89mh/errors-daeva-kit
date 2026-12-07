using System.Diagnostics;

namespace DaevaKit.Kit;

/// <summary>Shared bits of the kit. The kit and its modules speak English only.</summary>
public static class KitText
{
    public const string AppName = "Errors Daeva Kit";

    /// <summary>Opens a file, folder or web page with the program Windows has for it.</summary>
    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
