using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentValidation.Results;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Talearr.ReaderHandoff;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.Notifications.ReaderFolder;

// Talearr: copies each ebook imported from a download to a folder a reader app watches. The copy
// work, KEPUB conversion and the delivery log in talearr.db are the reader hand-off engine's.
public class ReaderFolder : NotificationBase<ReaderFolderSettings>
{
    private readonly ITalearrReaderHandoffService _readerHandoff;

    public ReaderFolder(ITalearrReaderHandoffService readerHandoff)
    {
        _readerHandoff = readerHandoff;
    }

    public override string Name => "Reader Folder";
    public override string Link => "https://github.com/crocodilestick/Calibre-Web-Automated";

    public override ValidationResult Test()
    {
        var validation = Settings.Validate();
        if (!validation.IsValid)
        {
            return validation;
        }

        var failures = new List<ValidationFailure>();
        var result = _readerHandoff.Test(Settings.ToHandoffSettings(Definition?.Id ?? 0));

        failures.AddRange(result.Errors.Select(e => new ValidationFailure(nameof(Settings.Folder), e)));
        failures.AddRange(result.Warnings.Select(w => new NzbDroneValidationFailure(nameof(Settings.ConvertToKepub), w) { IsWarning = true }));

        return new ValidationResult(failures);
    }

    public override void OnReleaseImport(BookDownloadMessage message)
    {
        var folder = Settings.Folder?.Trim();
        var files = (message.BookFiles ?? new List<MediaFiles.BookFile>())
            .Where(f => !string.IsNullOrWhiteSpace(f?.Path))
            .ToList();

        if (!string.IsNullOrWhiteSpace(folder) && files.Any(f => folder.IsParentPath(f.Path)))
        {
            throw new IOException($"Library files are inside the reader folder '{folder}'. Use a folder outside the library.");
        }

        _readerHandoff.HandOff(message.Author, files, Settings.ToHandoffSettings(Definition.Id));
    }
}
