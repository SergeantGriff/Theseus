using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace Theseus.Setup.Engine;

/// <summary>
/// The antivirus exception. It only covers the Theseus folder, which only administrators can change, and only Windows' own
/// antivirus gets it from here. Nothing is added unless the user pressed "Add exception".
/// </summary>
internal static class Antivirus
{
    private const string Mark = "AntivirusException";

    /// <summary>The names of other antivirus programs that are on. They need the exception by hand.</summary>
    public static IReadOnlyList<string> Others()
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            using var found = search.Get();
            return found.Cast<ManagementBaseObject>()
                .Where(p => ((Convert.ToInt32(p["productState"]) >> 12) & 0xF) == 1)
                .Select(p => Convert.ToString(p["displayName"]) ?? "")
                .Where(n => n.Length is > 0 and < 60 && n.IndexOf("Defender", StringComparison.OrdinalIgnoreCase) < 0).Distinct().ToList();
        }
        catch (Exception ex) when (IsWindowsProblem(ex))
        {
            return []; // Windows Server doesn't keep this list
        }
    }

    public static bool Has(string folder)
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT ExclusionPath FROM MSFT_MpPreference");
            using var found = search.Get();
            return found.Cast<ManagementBaseObject>().Any(p => p["ExclusionPath"] is string[] all && all.Contains(folder, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (IsWindowsProblem(ex))
        {
            return false;
        }
    }

    /// <summary>Says whether Windows really has it now. Some PCs don't let any program change this.</summary>
    public static bool Add(string folder, SetupLog log) => Change("Add", folder, log) && Has(folder);

    public static void Remove(string folder, SetupLog log) => Change("Remove", folder, log);

    private static bool Change(string how, string folder, SetupLog log)
    {
        try
        {
            using var preferences = new ManagementClass(@"root\Microsoft\Windows\Defender", "MSFT_MpPreference", null);
            using var what = preferences.GetMethodParameters(how);
            what["ExclusionPath"] = new[] { folder };
            using var answer = preferences.InvokeMethod(how, what, null);
            log.Info($"Antivirus exception, {how}: {answer?["ReturnValue"]}");
            return true;
        }
        catch (Exception ex) when (IsWindowsProblem(ex))
        {
            log.Warn($"Antivirus exception, {how}: {ex.Message}");
            return false;
        }
    }

    private static bool IsWindowsProblem(Exception ex) => ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidCastException or FormatException;

    // Written next to the Uninstall button, so only an exception that Theseus added is ever taken away.

    public static void Remember(bool byTheseus)
    {
        using var key = Registry.LocalMachine.CreateSubKey(WindowsIntegration.UninstallKey);
        key.SetValue(Mark, byTheseus ? "added by Theseus" : "added by hand");
    }

    public static bool AddedByTheseus => Read() == "added by Theseus";

    public static bool AddedByHand => Read() == "added by hand";

    private static string? Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(WindowsIntegration.UninstallKey);
        return key?.GetValue(Mark) as string;
    }
}
