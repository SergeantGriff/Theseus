// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Engine/SetupLog.cs.
// Changed: English, and nothing is written to the PC unless something fails or a log was asked for.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Theseus.Setup.Engine;

internal sealed class SetupLog
{
    private readonly StringBuilder _lines = new();

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception ex) => Write("FAIL", $"{message}: {ex.GetType().Name}: {ex.Message}");

    private void Write(string level, string message) =>
        _lines.AppendLine($"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level}] {message}");

    /// <summary>Saves the log and returns where, or null if even that didn't work.</summary>
    public string? Save(string? path)
    {
        try
        {
            path ??= Path.Combine(Path.GetTempPath(), $"Theseus-Setup-{Guid.NewGuid():N}.log");
            File.WriteAllText(path, _lines.ToString(), new UTF8Encoding(false));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
