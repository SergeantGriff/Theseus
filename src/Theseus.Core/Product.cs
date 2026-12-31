using System.Reflection;

namespace Theseus.Core;

/// <summary>What Theseus is called and which version this is. Every Theseus program asks here.</summary>
public static class Product
{
    public const string Name = "Theseus";
    public const string FullName = "Theseus Automatic Mod Scanner";

    /// <summary>What Windows calls the background service and the guard helper.</summary>
    public const string Service = "Theseus", Guard = "TheseusGuard";

    public static string Version { get; } =
        typeof(Product).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
}
