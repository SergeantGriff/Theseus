using Microsoft.Win32;
using Theseus.Core;
using Theseus.Core.Windows;

namespace Theseus.Service;

/// <summary>What Self-protection looks after.</summary>
public sealed record SelfProtectionRules
{
    /// <summary>The folder Theseus is installed in.</summary>
    public required string Folder { get; init; }
    public required ProgramFiles Files { get; init; }

    /// <summary>The setting "Start with Windows".</summary>
    public required Func<bool> StartWithWindows { get; init; }

    /// <summary>Other things to look at: what they're called, and a check that returns true when it had to put something back.</summary>
    public required IReadOnlyList<(string Name, Func<bool> Repair)> Also { get; init; }

    /// <summary>Something was changed and put back. Gets their names.</summary>
    public required Action<IReadOnlyList<string>> Changed { get; init; }
    public required Action<string> Log { get; init; }
}

/// <summary>
/// Makes sure every 10 seconds that Theseus's startup, files and settings are the way it left them, and puts back whatever
/// changed. It also closes the two Windows services off, so other programs can't stop, change or delete them. Adapted from
/// Rempart's Citadel.
/// </summary>
public sealed class SelfProtection(SelfProtectionRules rules) : IDisposable
{
    public const string ServiceFile = "Theseus.Service.exe", GuardFile = "Theseus.Guard.exe", WindowFile = "Theseus.exe";

    private const string Services = @"SYSTEM\CurrentControlSet\Services\", Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        StartOptions = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\", EndOptions = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SilentProcessExit\",
        SafeBoot = @"SYSTEM\CurrentControlSet\Control\SafeBoot\";

    private static readonly string[] OwnPrograms = [WindowFile, ServiceFile, GuardFile, "Theseus.Opener.exe", "Theseus.Node.exe", "Theseus.Setup.exe"];

    private readonly Lock _gate = new();
    private Timer? _timer;
    private int _count;
    private bool _fresh;

    public bool IsOn => _timer is not null;

    private string StartLine => $"\"{Path.Combine(rules.Folder, WindowFile)}\" --tray";

    /// <summary>Puts everything right, closes it off, and keeps looking. Returns what had been changed.</summary>
    /// <param name="fresh">
    /// Theseus was just installed, updated, or switched off by the user. Then it's normal that nothing is locked yet.
    /// </param>
    public IReadOnlyList<string> Start(bool fresh)
    {
        lock (_gate)
        {
            Programs.CloseOff();
            _fresh = fresh;
            bool filesUnknown = !fresh && rules.Files.IsNew;
            var changed = Look(everything: true).ToList();
            _fresh = false;
            if (filesUnknown)
            {
                // Other files than the last time, and the installer didn't stop Theseus to put them there.
                changed.Add("Program files");
            }
            foreach (string kind in new[] { "Minimal", "Network" })
            {
                // Also started in safe mode, only to open the locks there. Otherwise nobody could repair the PC.
                using var key = Registry.LocalMachine.CreateSubKey($"{SafeBoot}{kind}\\{Product.Service}");
                key.SetValue("", "Service");
            }

            rules.Files.Hold();
            _timer ??= new Timer(_ => Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
            return changed;
        }
    }

    /// <summary>Opens every lock: for an update, for safe mode, or because the user turned Self-protection off.</summary>
    public void StepAside()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            OpenServices();
            rules.Files.LetGo();
        }
    }

    public static void OpenServices()
    {
        ServiceControl.SetRights(Product.Service, ServiceControl.Open);
        ServiceControl.SetRights(Product.Guard, ServiceControl.Open);
    }

    private void Tick()
    {
        if (!_gate.TryEnter())
        {
            return; // the last look is still going on
        }

        try
        {
            if (_timer is null)
            {
                return;
            }

            var changed = Look(everything: ++_count % 180 == 0); // reading every file again only happens twice an hour
            if (changed.Count > 0)
            {
                rules.Changed(changed);
            }
        }
        finally
        {
            _gate.Exit();
        }
    }

    /// <summary>Looks at everything once.</summary>
    internal IReadOnlyList<string> Look(bool everything)
    {
        var changed = new List<string>();
        void Try(string name, Func<bool> repair)
        {
            try
            {
                if (repair())
                {
                    rules.Log($"something changed {name}. It was put back.");
                    changed.Add(name);
                }
            }
            catch (Exception ex)
            {
                rules.Log($"couldn't check {name}: {ex.Message}");
            }
        }

        Try("Start with Windows", () => RepairService(Product.Service, ServiceFile) | RepairService(Product.Guard, GuardFile) | RepairStartLine());
        Try("How Theseus starts", RemoveTraps);
        Try("Self-protection", Lock);
        if (everything || !rules.Files.AllThere())
        {
            Try("Program files", () =>
            {
                bool repaired = rules.Files.Check().Count > 0;
                rules.Files.Hold();
                return repaired;
            });
        }

        foreach (var (name, repair) in rules.Also)
        {
            Try(name, repair);
        }

        return changed;
    }

    private bool RepairService(string name, string file)
    {
        using var key = Registry.LocalMachine.CreateSubKey(Services + name);
        bool wasGone = key.GetValue("Type") is null, changed = false;
        foreach (var (what, wanted, kind) in new (string, object, RegistryValueKind)[]
        {
            ("Type", 0x10, RegistryValueKind.DWord), ("Start", rules.StartWithWindows() ? 2 : 3, RegistryValueKind.DWord), ("ErrorControl", 1, RegistryValueKind.DWord),
            ("ImagePath", $"\"{Path.Combine(rules.Folder, file)}\"", RegistryValueKind.ExpandString), ("ObjectName", "LocalSystem", RegistryValueKind.String)
        })
        {
            if (!wanted.Equals(key.GetValue(what, null, RegistryValueOptions.DoNotExpandEnvironmentNames)))
            {
                key.SetValue(what, wanted, kind);
                changed = true;
            }
        }

        // These would make it wait for something that never comes, take rights away from it, or load extra code into it.
        foreach (string extra in new[] { "DependOnService", "DependOnGroup", "RequiredPrivileges", "Environment" })
        {
            if (key.GetValue(extra) is not null)
            {
                key.DeleteValue(extra, false);
                changed = true;
            }
        }

        if (key.GetValue("FailureActions") is null)
        {
            changed |= ServiceControl.RestartAfter(name, 5, 10, 30);
        }

        if (wasGone)
        {
            // Somebody deleted the whole entry. Windows still has the service in its memory, and writes its rights back too.
            key.SetValue("DisplayName", name == Product.Service ? "Theseus" : "Theseus guard helper");
            ServiceControl.SetRights(name, rules.StartWithWindows() ? ServiceControl.Locked : ServiceControl.LockedButStartable);
        }

        return changed && !_fresh;
    }

    private bool RepairStartLine()
    {
        using var key = Registry.LocalMachine.CreateSubKey(Run);
        string? now = key.GetValue(Product.Name) as string, wanted = rules.StartWithWindows() ? StartLine : null;
        if (now == wanted)
        {
            return false;
        }

        if (wanted is null)
        {
            key.DeleteValue(Product.Name, false);
        }
        else
        {
            key.SetValue(Product.Name, wanted);
        }

        return !_fresh;
    }

    // Windows can be told to start something else whenever a program with a certain name starts. That's meant for programmers,
    // and malware uses it to keep security programs from starting.
    private static bool RemoveTraps()
    {
        bool found = false;
        foreach (string place in new[] { StartOptions, EndOptions })
        {
            foreach (string program in OwnPrograms)
            {
                using (var key = Registry.LocalMachine.OpenSubKey(place + program))
                {
                    if (key is null)
                    {
                        continue;
                    }
                }

                Registry.LocalMachine.DeleteSubKeyTree(place + program, false);
                found = true;
            }
        }

        return found;
    }

    private bool Lock()
    {
        string wanted = rules.StartWithWindows() ? ServiceControl.Locked : ServiceControl.LockedButStartable;
        bool changed = false;
        foreach (string name in new[] { Product.Service, Product.Guard })
        {
            if (ServiceControl.GetRights(name) is { } now && !ServiceControl.IsLocked(now))
            {
                changed |= ServiceControl.SetRights(name, wanted) && !_fresh;
            }
        }

        return changed;
    }

    /// <summary>The user changed "Start with Windows".</summary>
    public void SettingsChanged()
    {
        lock (_gate)
        {
            if (!IsOn)
            {
                return;
            }

            string wanted = rules.StartWithWindows() ? ServiceControl.Locked : ServiceControl.LockedButStartable;
            RepairService(Product.Service, ServiceFile);
            RepairService(Product.Guard, GuardFile);
            RepairStartLine();
            ServiceControl.SetRights(Product.Service, wanted);
            ServiceControl.SetRights(Product.Guard, wanted);
        }
    }

    public void Dispose() => _timer?.Dispose();
}
