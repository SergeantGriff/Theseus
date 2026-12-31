using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Theseus.Core.Windows;

/// <summary>The user isn't logged in, so there's nobody whose rights could be used. Their files can wait until they are.</summary>
public sealed class NobodyLoggedInException() : IOException("the user isn't logged in");

/// <summary>
/// The service has full rights, but it only touches the user's files with the user's own. So whatever tricks a file or a
/// folder plays, Theseus can't do more there than the user could. Everything that opens, lists, renames or deletes one of
/// the user's files goes through here.
/// </summary>
public static class UserRights
{
    /// <summary>
    /// Set once by the service. It returns the user's rights, or null when they aren't logged in. While it isn't set,
    /// everything runs with the rights that the program has anyway.
    /// </summary>
    public static Func<SafeAccessTokenHandle?>? Token { get; set; }

    public static bool Available => Token is null || Token() is not null;

    public static T Run<T>(Func<T> work)
    {
        if (Token is not { } token)
        {
            return work();
        }

        return WindowsIdentity.RunImpersonated(token() ?? throw new NobodyLoggedInException(), work);
    }

    public static void Run(Action work) => Run(() =>
    {
        work();
        return true;
    });
}
