using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Theseus.Core.Protecting;

/// <summary>What the service tells the guard helper. Nothing but Windows itself can use these.</summary>
[SupportedOSPlatform("windows")]
public static class GuardSignal
{
    /// <summary>Make room for an update.</summary>
    public const string Leave = @"Global\Theseus.Guard.Leave";

    /// <summary>The service still moves. Another program could freeze it instead of ending it.</summary>
    public const string Alive = @"Global\Theseus.Guard.Alive";

    public static EventWaitHandle Make(string name)
    {
        var rights = new EventWaitHandleSecurity();
        rights.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        var made = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, rights);
        made.Reset();
        return made;
    }

    public static void Send(string name)
    {
        if (EventWaitHandle.TryOpenExisting(name, out var guard))
        {
            using (guard)
            {
                guard.Set();
            }
        }
    }
}
