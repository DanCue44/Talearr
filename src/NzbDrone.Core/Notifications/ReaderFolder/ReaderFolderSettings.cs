using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Talearr.ReaderHandoff;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace NzbDrone.Core.Notifications.ReaderFolder;

public class ReaderFolderSettingsValidator : AbstractValidator<ReaderFolderSettings>
{
    public ReaderFolderSettingsValidator()
    {
        RuleFor(c => c.Folder).IsValidPath();
        RuleFor(c => c.Formats).NotEmpty().WithMessage("Select at least one ebook format.");
        RuleForEach(c => c.Formats).Must(value => Enum.IsDefined(typeof(TalearrReaderFormat), value))
            .WithMessage("Select a supported ebook format.");
    }
}

// Talearr: a folder a reader app watches, such as the ingest folder of Calibre-Web Automated
// (#11, first built by TuSKan as a CWA connector). Replaces the Reader hand-off setting.
public class ReaderFolderSettings : IProviderConfig
{
    private static readonly ReaderFolderSettingsValidator Validator = new ReaderFolderSettingsValidator();

    [FieldDefinition(0, Label = "Folder", Type = FieldType.Path, HelpText = "The folder your reader app watches, as Talearr sees it, for example the Calibre-Web Automated ingest folder. Use a folder outside your library.")]
    public string Folder { get; set; }

    [FieldDefinition(1, Label = "Formats", Type = FieldType.Select, SelectOptions = typeof(TalearrReaderFormat), HelpText = "Ebook formats to copy. Files ending in .kepub.epub match either EPUB or KEPUB.")]
    public IEnumerable<int> Formats { get; set; } = new[] { (int)TalearrReaderFormat.EPUB };

    [FieldDefinition(2, Label = "Author Folder", Type = FieldType.Checkbox, HelpText = "Put each copy in a subfolder named after the author.")]
    public bool AuthorFolder { get; set; }

    [FieldDefinition(3, Label = "Convert to KEPUB", Type = FieldType.Checkbox, HelpText = "Convert EPUB copies to KEPUB for Kobo readers. Needs kepubify on PATH. The library file is never changed.")]
    public bool ConvertToKepub { get; set; }

    public TalearrReaderHandoffSettings ToHandoffSettings(int target)
    {
        return new TalearrReaderHandoffSettings
        {
            Enabled = true,
            Path = Folder ?? string.Empty,
            AuthorFolder = AuthorFolder,
            ConvertToKepub = ConvertToKepub,
            Target = target,
            Formats = (Formats ?? Enumerable.Empty<int>()).ToList()
        };
    }

    public NzbDroneValidationResult Validate() => new NzbDroneValidationResult(Validator.Validate(this));
}
