using System;
using System.Diagnostics;
using System.Globalization;
using QuestPatcher.Resources;
using Serilog;

namespace QuestPatcher.Utils;

public static class Util
{
    public static bool IsUiSimplifiedChinese => (Strings.Culture ?? CultureInfo.CurrentUICulture).IsSimplifiedChinese();

    public static void OpenWebpage(string url)
    {
        ProcessStartInfo psi = new()
        {
            FileName = url,
            UseShellExecute = true
        };
        try
        {
            Process.Start(psi);
        }
        catch (Exception e)
        {
            Log.Error(e, "Failed to open webpage: {Url}", url);
        }
    }
}
