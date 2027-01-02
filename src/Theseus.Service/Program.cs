using Theseus.Core;
using Theseus.Core.Storage;
using Theseus.Core.Windows;

namespace Theseus.Service;

internal static class Program
{
    public static int Main()
    {
        if (new TheseusService().Run())
        {
            return 0;
        }

        Console.Error.WriteLine("The background service of Theseus. Windows starts it by itself.");
        return 1;
    }
}

internal sealed class TheseusService() : WindowsService(Product.Service)
{
    private Protection? _protection;

    private static string Data => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Product.Name);

    protected override void OnStart()
    {
        if (Programs.SafeMode)
        {
            SelfProtection.OpenServices(); // so the PC can always be repaired
            Locked = false;
            End();
            return;
        }

        _protection = new Protection(new Place { Programs = AppContext.BaseDirectory.TrimEnd('\\'), Data = Data, Installed = true });
        _protection.EndForUpdate = () => End();
        _protection.LockChanged = locked => Locked = locked;
        Locked = _protection.Locked;
    }

    protected override void OnWake() => _protection?.Woke();

    protected override void OnSession() => _protection?.SessionChanged();

    protected override void OnEnd(EndReason reason)
    {
        if (reason != EndReason.Own)
        {
            _protection?.WriteEnd(reason == EndReason.Shutdown ? "shutdown" : "asked");
        }

        _protection?.Dispose();
    }

    protected override void Failed(Exception problem)
    {
        try
        {
            if (!DataFolder.IsReady(Data))
            {
                return; // somebody else made that folder, and nothing gets written there with the rights of Windows
            }

            using var log = new LogFile(Path.Combine(Data, "logs"), "problems");
            log.Write(problem.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // There's nowhere to write it.
        }
    }
}
