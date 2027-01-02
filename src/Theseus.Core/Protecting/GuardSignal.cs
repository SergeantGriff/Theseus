using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Theseus.Core.Protecting;

/// <summary>
/// What the service tells the guard helper. The names are in a private place of Windows that only programs running as Windows
/// itself can enter. With normal names, any program could take them first, and then neither of the two could start.
/// </summary>
[SupportedOSPlatform("windows")]
public static class GuardSignal
{
    private const string Place = "TheseusGuard";

    /// <summary>Make room for an update.</summary>
    public const string Leave = Place + @"\Leave";

    /// <summary>The service still moves. Another program could freeze it instead of ending it.</summary>
    public const string Alive = Place + @"\Alive";

    private static readonly Lock Gate = new();
    private static IntPtr _place; // open for as long as this program runs

    public static EventWaitHandle Make(string name)
    {
        Enter();
        var rights = new EventWaitHandleSecurity();
        rights.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        var made = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, rights);
        made.Reset();
        return made;
    }

    /// <summary>False when the guard helper isn't there to hear it. It never throws, because the service sends this all the time.</summary>
    public static bool Send(string name)
    {
        try
        {
            Enter();
            if (!EventWaitHandle.TryOpenExisting(name, out var guard))
            {
                return false;
            }

            using (guard)
            {
                return guard.Set();
            }
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    // Whoever comes first makes the place, and the other one opens it.
    private static void Enter()
    {
        lock (Gate)
        {
            if (_place != IntPtr.Zero)
            {
                return;
            }

            var closed = new RawSecurityDescriptor("D:(A;;GA;;;SY)");
            var rights = new byte[closed.BinaryLength];
            closed.GetBinaryForm(rights, 0);
            var held = GCHandle.Alloc(rights, GCHandleType.Pinned);
            var security = new Security { Size = Marshal.SizeOf<Security>(), Rights = held.AddrOfPinnedObject() };
            IntPtr edge = CreateBoundaryDescriptorW("Theseus.Guard", 0);
            var who = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var sid = new byte[who.BinaryLength];
            who.GetBinaryForm(sid, 0);
            try
            {
                if (edge == IntPtr.Zero || !AddSIDToBoundaryDescriptor(ref edge, sid))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }

                for (int i = 0; i < 5 && _place == IntPtr.Zero; i++)
                {
                    _place = CreatePrivateNamespaceW(ref security, edge, Place);
                    _place = _place != IntPtr.Zero ? _place : OpenPrivateNamespaceW(edge, Place);
                }

                if (_place == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
            finally
            {
                held.Free();
                if (edge != IntPtr.Zero)
                {
                    DeleteBoundaryDescriptor(edge);
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Security
    {
        public int Size;
        public IntPtr Rights;
        public int Inherit;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateBoundaryDescriptorW(string name, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddSIDToBoundaryDescriptor(ref IntPtr edge, byte[] sid);

    [DllImport("kernel32.dll")]
    private static extern void DeleteBoundaryDescriptor(IntPtr edge);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreatePrivateNamespaceW(ref Security rights, IntPtr edge, string place);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenPrivateNamespaceW(IntPtr edge, string place);
}
