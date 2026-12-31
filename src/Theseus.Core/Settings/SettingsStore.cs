using System.Security.Cryptography;
using System.Text;
using Theseus.Core.Storage;

namespace Theseus.Core.Settings;

/// <summary>The settings and the keys, saved and sealed.</summary>
public sealed class SettingsStore
{
    private const int Start = 12, Seal = 16;

    private readonly SealedTable<AppSettings> _settings;
    private readonly SealedTable<SavedState> _state;
    private readonly byte[] _lock;

    public SettingsStore(string folder, MasterKey key)
    {
        _settings = new SealedTable<AppSettings>(Path.Combine(folder, "settings.txt"), key.For("settings"));
        _state = new SealedTable<SavedState>(Path.Combine(folder, "state.txt"), key.For("state"));
        _lock = key.For("website keys");
        IsNew = !_settings.WasThere && _settings.Problem is null;
    }

    /// <summary>Nothing was saved before. Then the folders to scan still have to be found.</summary>
    public bool IsNew { get; }

    /// <summary>The settings were damaged, and so was their copy. Theseus went back to the defaults and says so.</summary>
    public bool WasReset => !_settings.WasThere && _settings.Problem is not null;

    public IEnumerable<string> Problems => new[] { _settings.Problem, _state.Problem }.OfType<string>();

    public AppSettings Now => _settings.Data;

    public SavedState State => _state.Data;

    public event Action<AppSettings, AppSettings>? Changed;

    public void Change(AppSettings next)
    {
        var before = _settings.Data;
        _settings.Change(next, bothCopies: true);
        Changed?.Invoke(before, next);
    }

    public void SaveState() => _state.Change(_state.Data, bothCopies: true);

    /// <summary>Puts the files back when something else changed or deleted them. True when that was needed.</summary>
    public bool Repair() => _settings.Repair() | _state.Repair();

    /// <summary>A key for a website, or "" when there's none.</summary>
    public string Key(string site)
    {
        if (!_state.Data.Keys.TryGetValue(site, out string? saved))
        {
            return "";
        }

        try
        {
            byte[] all = Convert.FromBase64String(saved), text = new byte[all.Length - Start - Seal];
            using var aes = new AesGcm(_lock, Seal);
            aes.Decrypt(all.AsSpan(0, Start), all.AsSpan(Start + Seal), all.AsSpan(Start, Seal), text, Encoding.UTF8.GetBytes(site));
            return Encoding.UTF8.GetString(text);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or OverflowException)
        {
            return "";
        }
    }

    /// <summary>Saves a key. "" removes it.</summary>
    public void SetKey(string site, string key)
    {
        if (key.Length == 0)
        {
            _state.Data.Keys.Remove(site);
        }
        else
        {
            byte[] text = Encoding.UTF8.GetBytes(key), all = new byte[Start + Seal + text.Length];
            RandomNumberGenerator.Fill(all.AsSpan(0, Start));
            using var aes = new AesGcm(_lock, Seal);
            aes.Encrypt(all.AsSpan(0, Start), text, all.AsSpan(Start + Seal), all.AsSpan(Start, Seal), Encoding.UTF8.GetBytes(site));
            _state.Data.Keys[site] = Convert.ToBase64String(all);
        }

        SaveState();
    }
}
