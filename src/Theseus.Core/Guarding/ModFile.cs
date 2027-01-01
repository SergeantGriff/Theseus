using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

/// <summary>Another program is using the file, so Windows won't let anyone move it.</summary>
public sealed class FileInUseException(string path) : IOException(Path.GetFileName(path) + " is in use");

/// <summary>There's already a file with that name. Theseus never writes over one.</summary>
public sealed class NameTakenException(string path) : IOException(Path.GetFileName(path) + " already exists");

/// <summary>The path leads somewhere else than it says, so nothing is done with it.</summary>
public sealed class LeadsElsewhereException(string path) : IOException(Path.GetFileName(path) + " leads somewhere else");

/// <summary>
/// One of the user's files, opened once. Its fingerprint is read, and it's renamed or deleted, through that one opening. So
/// nothing can be swapped in between, and a folder that suddenly points somewhere else can't trick Theseus into touching
/// another file. Adapted from Rempart's GuardedFile.
/// </summary>
public sealed class ModFile : IDisposable
{
    private readonly string _path;
    private readonly SafeFileHandle _handle;
    private readonly string? _link;

    private ModFile(string path, SafeFileHandle handle, string? link)
    {
        _path = path;
        _handle = handle;
        _link = link;
    }

    /// <summary>
    /// Opens a file. While it's open, nothing can write to it.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="toMove">True when it has to be renamed or deleted. That fails while the game is using it.</param>
    public static ModFile Open(string path, bool toMove) => UserRights.Run(() => OpenNow(path, toMove));

    /// <summary>Opens one of Theseus's own files, only to read it. The user can't do that.</summary>
    internal static ModFile OpenOwn(string path) => new(path, File.OpenHandle(path, options: FileOptions.SequentialScan), null);

    /// <summary>Whether anything has that name.</summary>
    public static bool Exists(string path) => UserRights.Run(() => Path.Exists(path));

    /// <summary>Whether the folder that a file belongs in is there. Without it, nothing can be said about the file.</summary>
    public static bool HasFolder(string path) => UserRights.Run(() => Directory.Exists(Path.GetDirectoryName(path)));

    private static ModFile OpenNow(string path, bool toMove)
    {
        string? link = new FileInfo(path).LinkTarget;
        if (!OperatingSystem.IsWindows())
        {
            // Only for tests: everything but Windows itself works the same.
            return new ModFile(path, link is null ? File.OpenHandle(path, options: FileOptions.SequentialScan) : new SafeFileHandle(), link);
        }

        const uint read = 0x80000000, delete = 0x00010000, attributes = 0x80;
        const uint theLinkItself = 0x00200000, inOrder = 0x08000000;
        uint access = (link is null ? read : attributes) | (toMove ? delete : 0);
        var handle = CreateFileW(Long(path), access, 1 | 4, IntPtr.Zero, 3, link is null ? inOrder : theLinkItself, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw Failed(path);
        }

        try
        {
            CheckPlace(path, handle);
            return new ModFile(path, handle, link);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Where a link points, or null when the path is a normal file.</summary>
    public static string? LinkOf(string path) => UserRights.Run(() => new FileInfo(path).LinkTarget);

    /// <summary>The fingerprint of a file as it is right now.</summary>
    public static string Sha256Of(string path)
    {
        using var file = Open(path, toMove: false);
        return file.Sha256();
    }

    /// <summary>
    /// The file's fingerprint. A link is never followed: its own fingerprint is made from where it points, and from the size
    /// and date of what's there, so it changes when any of those do.
    /// </summary>
    public string Sha256()
    {
        if (_link is not null)
        {
            string about = UserRights.Run(() =>
            {
                var target = new FileInfo(Path.Combine(Path.GetDirectoryName(_path)!, _link));
                return $"link to {_link}, {(target.Exists ? $"{target.Length} {target.LastWriteTimeUtc.Ticks}" : "nothing there")}";
            });
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(about)));
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        ReadAll(part => hash.AppendData(part));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Reads the file from start to end, in pieces.</summary>
    public void ReadAll(Action<ReadOnlySpan<byte>> each)
    {
        if (_link is not null)
        {
            throw new LeadsElsewhereException(_path);
        }

        var part = new byte[1 << 20];
        long at = 0;
        int n;
        while ((n = RandomAccess.Read(_handle, part, at)) > 0)
        {
            each(part.AsSpan(0, n));
            at += n;
        }
    }

    /// <summary>Renames exactly this file, inside its own folder. It never replaces another one.</summary>
    public void Rename(string to) => UserRights.Run(() => RenameNow(to));

    private void RenameNow(string to)
    {
        if (!string.Equals(Path.GetDirectoryName(to), Path.GetDirectoryName(_path), StringComparison.Ordinal))
        {
            throw new ArgumentException("A mod only gets a new name, never a new folder", nameof(to));
        }

        if (!OperatingSystem.IsWindows())
        {
            if (Path.Exists(to))
            {
                throw new NameTakenException(to);
            }

            File.Move(_path, to);
            return;
        }

        byte[] name = Encoding.Unicode.GetBytes(Long(to));
        int size = 24 + name.Length;
        IntPtr info = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(new byte[size], 0, info, size);
            Marshal.WriteInt32(info, 16, name.Length);
            Marshal.Copy(name, 0, info + 20, name.Length);
            if (!SetFileInformationByHandle(_handle, 3, info, size))
            {
                throw Failed(to);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(info);
        }
    }

    /// <summary>Deletes exactly this file, also when it's marked read-only.</summary>
    public void Delete() => UserRights.Run(DeleteNow);

    private void DeleteNow()
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Delete(_path);
            return;
        }

        uint now = 0x1 | 0x2 | 0x10; // delete, free the name right away, even if it's read-only
        if (!SetFileInformationByHandle(_handle, 21, ref now, 4))
        {
            uint plain = 1; // USB sticks and other disks that don't know the newer way
            if (!SetFileInformationByHandle(_handle, 4, ref plain, 1))
            {
                throw Failed(_path);
            }
        }
    }

    public void Dispose() => _handle.Dispose();

    // ---- does the path really lead where it says

    private static void CheckPlace(string path, SafeFileHandle file)
    {
        string folder = Path.GetDirectoryName(path)!;
        using var opened = CreateFileW(Long(folder), 0x80, 1 | 2 | 4, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (opened.IsInvalid)
        {
            throw Failed(folder);
        }

        string? real = RealPath(opened), found = RealPath(file);
        if (real is null || found is null)
        {
            return; // a disk that can't say, such as some network drives
        }

        if (!string.Equals(Path.GetDirectoryName(found), real.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetDirectoryName(found), real, StringComparison.OrdinalIgnoreCase))
        {
            throw new LeadsElsewhereException(path);
        }

        if (IsDiverted(Full(folder), real))
        {
            throw new LeadsElsewhereException(path);
        }
    }

    // A mods folder on another disk is fine. One that leads into Windows, an installed program or another user's files isn't.
    private static bool IsDiverted(string asked, string real) =>
        !In(asked, Guarded) && (In(real, Guarded) || (UserOf(real) is { } user && !user.Equals(UserOf(asked) ?? user, StringComparison.OrdinalIgnoreCase)));

    private static readonly string[] Guarded =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
    ];

    private static bool In(string path, string[] folders) => folders.Any(f => f.Length > 0 && (path + "\\").StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static string? UserOf(string path)
    {
        string? users = Path.GetDirectoryName(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments)));
        if (string.IsNullOrEmpty(users) || !path.StartsWith(users + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string name = path[(users.Length + 1)..].Split('\\')[0];
        return name.Equals("Public", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private static string? RealPath(SafeFileHandle handle)
    {
        var text = new char[33000];
        uint length = GetFinalPathNameByHandleW(handle, text, (uint)text.Length, 0);
        if (length == 0 || length >= text.Length)
        {
            return null;
        }

        string path = new(text, 0, (int)length);
        return path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path[8..] : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <summary>Where a folder really is, so two ways to write the same place can be compared.</summary>
    public static string RealFolder(string path) => UserRights.Run(() => RealFolderNow(path));

    private static string RealFolderNow(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        using var folder = CreateFileW(Long(path), 0x80, 1 | 2 | 4, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        return folder.IsInvalid ? path : Path.TrimEndingDirectorySeparator(RealPath(folder) ?? path);
    }

    // Windows also has short names for folders, such as PROGRA~1. They mean the same place.
    private static string Full(string path)
    {
        var text = new char[33000];
        uint length = GetLongPathNameW(Long(path), text, (uint)text.Length);
        string full = length == 0 || length >= text.Length ? path : new string(text, 0, (int)length);
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full[4..] : full;
    }

    private static string Long(string path) => path.Length > 2 && path[1] == ':' ? @"\\?\" + path.Replace('/', '\\') : path;

    private static Exception Failed(string path)
    {
        int code = Marshal.GetLastPInvokeError();
        return code switch
        {
            2 => new FileNotFoundException("There's no file " + Path.GetFileName(path), path),
            3 => new DirectoryNotFoundException(path),
            5 => new UnauthorizedAccessException("Windows doesn't allow it: " + Path.GetFileName(path)),
            32 or 33 => new FileInUseException(path),
            80 or 183 => new NameTakenException(path),
            _ => new IOException(new Win32Exception(code).Message, unchecked((int)0x80070000) | code)
        };
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string path, [Out] char[] longPath, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint size, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref uint info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, IntPtr info, int size);
}
