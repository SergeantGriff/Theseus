// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Engine/ServiceOps.cs.
// Changed: English, two services (Theseus and its guard helper), the installed copy of this program asks Theseus to stop, and
// a service that stayed locked after a crash can still be unlocked.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Theseus.Setup.Engine;

/// <summary>Theseus's two Windows services: made, started, stopped and removed.</summary>
internal static class ServiceOps
{
    private const string Channel = "Theseus.Control.v1";

    // Administrators may do everything again.
    private const string OpenRights = "D:(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";

    private static readonly (string Name, string Title, string About, string File)[] Services =
    [
        ("Theseus", "Theseus", "Scans Minecraft mods before they can run.", "Theseus.Service.exe"),
        ("TheseusGuard", "Theseus guard helper", "Starts Theseus again when something stops it.", "Theseus.Guard.exe")
    ];

    public static bool Exist => Services.Any(s => ProgramOf(s.Name) is not null);

    /// <summary>Asks Theseus itself to stop.</summary>
    public static bool AskToStop(SetupLog log) => AskHere(Questions.Stop, null, log, 5)?.Contains("\"ok\":true") == true;

    /// <summary>
    /// Asks Theseus something, and returns its whole answer or null. It only listens to this program when it runs from the
    /// Theseus folder, so the installer lets the copy in there ask for it. That copy gets the question through its own input,
    /// where no other program can read along. Keys never touch the disk.
    /// </summary>
    public static string? Ask(string directory, string command, string? json, SetupLog log, int seconds)
    {
        string installed = Path.Combine(directory, WindowsIntegration.UninstallerName);
        if (string.Equals(System.Reflection.Assembly.GetExecutingAssembly().Location, installed, StringComparison.OrdinalIgnoreCase))
        {
            return AskHere(command, json, log, seconds);
        }

        if (!File.Exists(installed))
        {
            return null;
        }

        using var helper = Process.Start(new ProcessStartInfo(installed, "/ask " + seconds) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        helper.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(command + "\n" + json)));
        helper.StandardInput.Close();
        var answer = helper.StandardOutput.ReadToEndAsync();
        if (!helper.WaitForExit((seconds + 40) * 1000))
        {
            helper.Kill();
            log.Warn($"No answer to {command} in time.");
            return null;
        }

        string text = answer.Result.Trim();
        string? said = text.Length == 0 ? null : Encoding.UTF8.GetString(Convert.FromBase64String(text));
        log.Info($"Theseus answered to {command}: {(said is null ? "nothing" : said.Contains("\"ok\":true") ? "yes" : said)}");
        return said;
    }

    /// <summary>The other side of <see cref="Ask"/>, in the installed copy.</summary>
    public static int Answer(int seconds)
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        string[] question = Encoding.UTF8.GetString(Convert.FromBase64String(input.ReadLine() ?? "")).Split(['\n'], 2);
        string? answer = AskHere(question[0], question.Length > 1 && question[1].Length > 0 ? question[1] : null, new SetupLog(), seconds);
        if (answer is null)
        {
            return 1;
        }

        using var output = new StreamWriter(Console.OpenStandardOutput());
        output.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(answer)));
        return 0;
    }

    private static string? AskHere(string command, string? json, SetupLog log, int seconds)
    {
        string? result = null;
        Exception? trouble = null;
        var asking = new Thread(() =>
        {
            try
            {
                result = AskPipe(command, json);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException)
            {
                trouble = ex;
            }
        })
        { IsBackground = true };
        asking.Start();
        if (!asking.Join(TimeSpan.FromSeconds(seconds + 30)) || result is null)
        {
            log.Warn($"Theseus didn't answer to {command}: {trouble?.Message ?? "it took too long"}");
            return null;
        }

        log.Info($"Theseus answered to {command}: {(result.Contains("\"ok\":true") ? "yes" : result)}");
        return result;
    }

    private static string AskPipe(string command, string? json)
    {
        // Right after it starts, Theseus needs a moment before it listens.
        using var pipe = new NamedPipeClientStream(".", Channel, PipeDirection.InOut);
        pipe.Connect(command == Questions.Stop ? 5000 : 30000);

        // Another program could have taken that name first. It would get the keys, and say that everything worked.
        string real = Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location)!, Services[0].File);
        if (!Native.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int server) || !string.Equals(WindowsIntegration.ImagePath(server), real, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("another program passes for Theseus");
        }

        byte[] ask = Encoding.UTF8.GetBytes($"{{\"t\":\"req\",\"id\":1,\"cmd\":\"{command}\"{(json is null ? "" : ",\"data\":" + json)}}}");
        pipe.Write(BitConverter.GetBytes(ask.Length), 0, 4);
        pipe.Write(ask, 0, ask.Length);
        pipe.Flush();
        while (true)
        {
            int length = BitConverter.ToInt32(ReadExactly(pipe, 4), 0);
            string answer = Encoding.UTF8.GetString(ReadExactly(pipe, length));
            if (answer.StartsWith("{\"t\":\"res\"", StringComparison.Ordinal))
            {
                return answer;
            }
        }
    }

    private static byte[] ReadExactly(Stream from, int count)
    {
        if (count is < 0 or > 16 << 20)
        {
            throw new IOException("an answer that makes no sense");
        }

        var data = new byte[count];
        for (int at = 0, n; at < count; at += n)
        {
            n = from.Read(data, at, count - at);
            if (n == 0)
            {
                throw new IOException("the answer stopped halfway");
            }
        }

        return data;
    }

    /// <summary>Stops the Theseus that's installed in this folder. If it doesn't answer any more, it's ended by force.</summary>
    public static void Stop(string directory, SetupLog log)
    {
        if (Services.All(s => ProgramOf(s.Name) is null or 0))
        {
            return;
        }

        if (ProgramOf("Theseus") > 0)
        {
            string installed = Path.Combine(directory, WindowsIntegration.UninstallerName);
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            bool asked = false;
            if (string.Equals(self, installed, StringComparison.OrdinalIgnoreCase))
            {
                asked = AskToStop(log);
            }
            else if (File.Exists(installed))
            {
                // "/stop" is the one option that every version knows, older ones too.
                using var helper = Process.Start(new ProcessStartInfo(installed, "/stop /quiet") { UseShellExecute = false, CreateNoWindow = true })!;
                asked = helper.WaitForExit(50000) && helper.ExitCode == 0;
            }

            log.Info(asked ? "Theseus is stopping." : "Theseus couldn't be asked to stop.");
            if (asked && WaitUntil(() => Services.All(s => ProgramOf(s.Name) is null or 0), 60))
            {
                Thread.Sleep(500); // Windows closes its files
                return;
            }
        }

        Force(log);
    }

    // Theseus hangs, or its files are broken. An administrator can always take a service back.
    private static void Force(SetupLog log)
    {
        log.Warn("Stopping Theseus by force.");
        foreach (var service in Services)
        {
            Unlock(service.Name, log);
            SetStart(service.Name, Native.ServiceDisabled); // or Windows would start it again
        }

        Native.EnablePrivilege("SeDebugPrivilege");
        foreach (var service in Services)
        {
            if (ProgramOf(service.Name) is > 0 and int id)
            {
                IntPtr program = Native.OpenProcess(0x1, false, id);
                bool ended = program != IntPtr.Zero && Native.TerminateProcess(program, 0);
                Native.CloseHandle(program);
                log.Info($"Ended {service.File}: {ended}");
            }
        }

        if (!WaitUntil(() => Services.All(s => ProgramOf(s.Name) is null or 0), 20))
        {
            throw new InvalidOperationException("Theseus couldn't be stopped. Restart the PC and try again.");
        }

        Thread.Sleep(500);
    }

    private static bool WaitUntil(Func<bool> done, int seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(200))
        {
            if (done())
            {
                return true;
            }
        }

        return done();
    }

    /// <summary>The number of the running program, 0 when it's stopped, and null when there's no such service.</summary>
    private static int? ProgramOf(string name) => With(name, Native.ServiceQueryStatus, service =>
    {
        var status = new int[9];
        return Native.QueryServiceStatusEx(service, 0, status, 36, out _) ? status[1] == 1 ? 0 : Math.Max(status[7], 1) : (int?)0;
    });

    /// <summary>Makes both services, or gives them the right settings again.</summary>
    public static void Create(string directory, SetupLog log)
    {
        IntPtr manager = Native.OpenSCManagerW(null, null, Native.ManagerAll);
        Check(manager != IntPtr.Zero, "Windows' list of services can't be opened");
        try
        {
            foreach (var service in Services)
            {
                string program = $"\"{Path.Combine(directory, service.File)}\"";
                Unlock(service.Name, log);
                IntPtr handle = Native.OpenServiceW(manager, service.Name, Native.ServiceAll);
                if (handle == IntPtr.Zero)
                {
                    handle = Native.CreateServiceW(manager, service.Name, service.Title, Native.ServiceAll, 0x10, Native.ServiceAutomatic, 1, program, null, IntPtr.Zero, null, null, null);
                    Check(handle != IntPtr.Zero, $"the service {service.Name} couldn't be added");
                    log.Info("Added the service " + service.Name);
                }
                else
                {
                    Check(Native.ChangeServiceConfigW(handle, 0x10, Native.ServiceAutomatic, 1, program, null, IntPtr.Zero, null, "LocalSystem", null, service.Title),
                        $"the service {service.Name} couldn't be changed");
                }

                try
                {
                    var about = new Native.ServiceDescription { Text = service.About };
                    Native.ChangeServiceConfig2W(handle, 1, ref about);
                    RestartWhenItCrashes(handle, log);
                }
                finally
                {
                    Native.CloseServiceHandle(handle);
                }
            }
        }
        finally
        {
            Native.CloseServiceHandle(manager);
        }
    }

    // After 5, 10 and then 30 seconds.
    private static void RestartWhenItCrashes(IntPtr service, SetupLog log)
    {
        int[] seconds = [5, 10, 30];
        IntPtr waits = Marshal.AllocHGlobal(8 * seconds.Length);
        try
        {
            for (int i = 0; i < seconds.Length; i++)
            {
                Marshal.WriteInt32(waits, 8 * i, 1);
                Marshal.WriteInt32(waits, (8 * i) + 4, seconds[i] * 1000);
            }

            var actions = new Native.ServiceFailureActions { ResetAfter = 86400, Count = seconds.Length, Actions = waits };
            int also = 1;
            if (!Native.ChangeServiceConfig2W(service, 2, ref actions) || !Native.ChangeServiceConfig2W(service, 4, ref also))
            {
                log.Warn("Windows didn't accept that the service starts again after a crash.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(waits);
        }
    }

    /// <summary>Starts both and makes sure that they keep running.</summary>
    public static void Start(SetupLog log)
    {
        foreach (var service in Services)
        {
            bool started = With(service.Name, Native.ServiceStart, s => (bool?)(Native.StartServiceW(s, 0, IntPtr.Zero) || Marshal.GetLastWin32Error() == 1056)) == true;
            Check(started && WaitUntil(() => StateOf(service.Name) == 4, 45), $"{service.Title} didn't start");
        }

        for (int i = 0; i < 15; i++)
        {
            Thread.Sleep(200);
            Check(Services.All(s => StateOf(s.Name) == 4), "Theseus started and stopped again");
        }

        log.Info("Theseus is running.");
    }

    private static int? StateOf(string name) => With(name, Native.ServiceQueryStatus, service =>
    {
        var status = new int[9];
        return Native.QueryServiceStatusEx(service, 0, status, 36, out _) ? status[1] : (int?)null;
    });

    public static void Remove(SetupLog log)
    {
        foreach (var service in Services)
        {
            if (ProgramOf(service.Name) is null)
            {
                continue;
            }

            Unlock(service.Name, log);
            bool removed = With(service.Name, Native.Delete, s => (bool?)(Native.DeleteService(s) || Marshal.GetLastWin32Error() == 1072)) == true;
            Check(removed && WaitUntil(() => ProgramOf(service.Name) is null, 15), $"the service {service.Name} couldn't be removed");
            log.Info("Removed the service " + service.Name);
        }
    }

    // Theseus opens its own locks when it stops the normal way. After a crash they can still be closed.
    private static void Unlock(string name, SetupLog log)
    {
        if (With(name, Native.WriteDac, s => (bool?)true) == true || ProgramOf(name) is null)
        {
            SetRights(name);
            return;
        }

        Native.EnablePrivilege("SeTakeOwnershipPrivilege");
        bool taken = With(name, Native.WriteOwner, s =>
        {
            Native.ConvertStringSecurityDescriptorToSecurityDescriptorW("O:BA", 1, out IntPtr owner, out _);
            bool worked = Native.SetServiceObjectSecurity(s, 0x1, owner);
            Native.LocalFree(owner);
            return (bool?)worked;
        }) == true;
        log.Info($"The service {name} was still locked. Unlocked: {taken && SetRights(name)}");
    }

    private static bool SetRights(string name) => With(name, Native.WriteDac, s =>
    {
        Native.ConvertStringSecurityDescriptorToSecurityDescriptorW(OpenRights, 1, out IntPtr rights, out _);
        bool worked = Native.SetServiceObjectSecurity(s, 0x4, rights);
        Native.LocalFree(rights);
        return (bool?)worked;
    }) == true;

    private static void SetStart(string name, uint start) => With(name, Native.ServiceChange, s =>
        (bool?)Native.ChangeServiceConfigW(s, uint.MaxValue, start, uint.MaxValue, null, null, IntPtr.Zero, null, null, null, null));

    private static T? With<T>(string name, uint access, Func<IntPtr, T?> use) where T : struct
    {
        IntPtr manager = Native.OpenSCManagerW(null, null, 0x1), service = IntPtr.Zero;
        try
        {
            service = manager == IntPtr.Zero ? IntPtr.Zero : Native.OpenServiceW(manager, name, access);
            return service == IntPtr.Zero ? null : use(service);
        }
        finally
        {
            if (service != IntPtr.Zero)
            {
                Native.CloseServiceHandle(service);
            }

            if (manager != IntPtr.Zero)
            {
                Native.CloseServiceHandle(manager);
            }
        }
    }

    private static void Check(bool worked, string problem)
    {
        if (!worked)
        {
            int code = Marshal.GetLastWin32Error();
            throw new InvalidOperationException(problem + (code == 0 ? "" : $" ({new Win32Exception(code).Message})"));
        }
    }
}
