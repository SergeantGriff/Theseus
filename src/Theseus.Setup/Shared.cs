// What the window's own parts (src/Theseus.UI/Kit) need to work on .NET Framework 4.8, which Windows already has.
using System;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit;
}

namespace Theseus.Core.Settings
{
    internal enum TextSize
    {
        Small,
        Normal,
        Large
    }

    /// <summary>The installer always looks the way the drawings do.</summary>
    internal sealed class AppSettings
    {
        public const string Gold = "#FABA28";
        public bool LightTheme { get; }
        public string Color => Gold;
        public TextSize TextSize => TextSize.Normal;
        public string MainFont => "";
        public string CountFont => "";
    }
}

namespace Theseus.UI.Kit
{
    internal static class Older
    {
        extension(Math)
        {
            public static double Clamp(double value, double least, double most) => Math.Max(least, Math.Min(most, value));

            public static int Clamp(int value, int least, int most) => Math.Max(least, Math.Min(most, value));
        }
    }
}
