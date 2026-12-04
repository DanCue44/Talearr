using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using FluentValidation.Results;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Talearr.ReaderHandoff;

namespace NzbDrone.Core.Notifications.CalibreWebAutomated;

public class CalibreWebAutomated : NotificationBase<CalibreWebAutomatedSettings>
{
    private static readonly object DeliveryLock = new object();
    private readonly IAppFolderInfo _appFolderInfo;
    private readonly ITalearrReaderHandoffService _readerHandoff;

    public CalibreWebAutomated(IAppFolderInfo appFolderInfo, ITalearrReaderHandoffService readerHandoff)
    {
        _appFolderInfo = appFolderInfo;
        _readerHandoff = readerHandoff;
    }

    public override string Name => "Calibre-Web Automated";
    public override string Link => "https://github.com/crocodilestick/Calibre-Web-Automated";

    /// <summary>Checks write access using a file that CWA will ignore.</summary>
    public override ValidationResult Test()
    {
        var validation = Settings.Validate();
        if (!validation.IsValid)
        {
            return validation;
        }

        var result = _readerHandoff.Test(new TalearrReaderHandoffSettings { Path = Settings.IngestFolder });
        return result.Success ? new ValidationResult() : new ValidationResult(new[] { new ValidationFailure(nameof(Settings.IngestFolder), result.Message) });
    }

    /// <summary>Delivers each imported EPUB to the configured CWA ingest folder.</summary>
    public override void OnReleaseImport(BookDownloadMessage message)
    {
        foreach (var file in message.BookFiles)
        {
            if (string.Equals(file.MediaType, "ebook", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetExtension(file.Path), ".epub", StringComparison.OrdinalIgnoreCase))
            {
                Deliver(file.Path);
            }
        }
    }

    private void Deliver(string path)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Settings.IngestFolder.Trim()));
        if (folder.IsParentPath(path))
        {
            throw new IOException($"The library file '{path}' is inside the CWA ingest folder.");
        }

        using var source = File.OpenRead(path);
        var digest = Convert.ToHexString(SHA256.HashData(source));
        var folderKey = OperatingSystem.IsWindows() ? folder.ToUpperInvariant() : folder;
        var folderDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folderKey)));
        var receipts = Path.Combine(_appFolderInfo.AppDataFolder, "cwa-deliveries", folderDigest);
        var receipt = Path.Combine(receipts, digest);
        var staged = Path.Combine(folder, $".talearr-{digest}.tmp");

        lock (DeliveryLock)
        {
            // A receipt means the entire copy was staged. Its rename is the handoff:
            // after a restart, a remaining staging file still needs publishing. A missing
            // one has already been published, even if CWA has since removed the EPUB.
            if (!File.Exists(receipt))
            {
                Directory.CreateDirectory(receipts);
                File.Delete(staged); // Discard any interrupted copy made before the receipt.
                source.Position = 0;
                try
                {
                    using (var copy = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(copy);
                        copy.Flush(true);
                    }

                    using var marker = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                }
                catch
                {
                    File.Delete(staged);
                    throw;
                }
            }
            else if (!File.Exists(staged))
            {
                return;
            }

            var destination = TalearrReaderHandoffService.FreeName(Path.Combine(folder, Path.GetFileName(path)));
            File.Move(staged, destination);
        }
    }
}
