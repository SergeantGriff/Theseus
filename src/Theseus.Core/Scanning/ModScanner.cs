using Theseus.Core.Online;
using Theseus.Core.Opening;

namespace Theseus.Core.Scanning;

/// <summary>Takes one file through all three Scan Methods.</summary>
public sealed class ModScanner(ModOpener opener, VirusTotal virusTotal, ModRecords records, string workFolder, TimeProvider? clock = null)
{
    /// <summary>Starts a record for a file: its fingerprints, and which site it came from.</summary>
    public static ScanRecord Begin(string mod, Fingerprint print, ScanSettings settings)
    {
        string site = DownloadNote.SiteOf(mod);
        var standing = Sites.Look(site, settings.TrustedSites, out string imitated);
        return new ScanRecord
        {
            Sha256 = print.Sha256,
            Sha512 = print.Sha512,
            CurseForgePrint = print.CurseForge,
            Size = print.Size,
            Name = Path.GetFileName(mod),
            SiteName = site,
            Site = standing,
            ImitatedSite = imitated
        };
    }

    /// <summary>
    /// Scans one file from start to end and waits for every answer that comes. A file that can't be read is tried once more.
    /// A site that doesn't answer leaves the record waiting, so it can be asked again later.
    /// </summary>
    public async Task<ScanRecord> Scan(string mod, ScanSettings settings, CancellationToken stop = default)
    {
        using var copy = PrivateCopy.Take(mod, workFolder);
        var record = Begin(mod, copy.Print, settings);
        if (settings.UseTheseusScanner)
        {
            while (record.Read is ReadState.NotYet or ReadState.FailedOnce)
            {
                opener.Read(copy, record, stop);
            }
        }

        if (settings.UseModrinth)
        {
            await records.Ask(record, stop).ConfigureAwait(false);
        }

        if (settings.UseVirusTotal)
        {
            var wait = virusTotal.UsedUpToday ? TimeSpan.Zero : virusTotal.Wait();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, clock ?? TimeProvider.System, stop).ConfigureAwait(false);
            }

            await virusTotal.Ask(record, stop).ConfigureAwait(false);
        }

        return record;
    }
}
