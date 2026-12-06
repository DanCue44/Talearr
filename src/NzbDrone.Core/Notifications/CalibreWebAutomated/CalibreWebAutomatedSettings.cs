using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace NzbDrone.Core.Notifications.CalibreWebAutomated;

public enum CwaFormat
{
    EPUB = 1,
    PDF = 2,
    KEPUB = 3,
    MOBI = 4,
    AZW = 5,
    AZW3 = 6
}

public class CalibreWebAutomatedSettingsValidator : AbstractValidator<CalibreWebAutomatedSettings>
{
    public CalibreWebAutomatedSettingsValidator()
    {
        RuleFor(c => c.IngestFolder).IsValidPath();
        RuleFor(c => c.Formats).NotEmpty().WithMessage("Select at least one ebook format.");
        RuleForEach(c => c.Formats).Must(value => Enum.IsDefined(typeof(CwaFormat), value))
            .WithMessage("Select a supported ebook format.");
    }
}

public class CalibreWebAutomatedSettings : IProviderConfig
{
    private static readonly CalibreWebAutomatedSettingsValidator Validator = new CalibreWebAutomatedSettingsValidator();

    [FieldDefinition(0, Label = "Ingest Folder", Type = FieldType.Path, HelpText = "CWA's ingest folder as seen by Talearr. Use a dedicated folder outside your library.")]
    public string IngestFolder { get; set; }

    [FieldDefinition(1, Label = "Formats", Type = FieldType.Select, SelectOptions = typeof(CwaFormat), HelpText = "Choose which ebook formats Talearr copies to CWA after import. Files ending in .kepub.epub match either EPUB or KEPUB.")]
    public IEnumerable<int> Formats { get; set; } = new[] { (int)CwaFormat.EPUB };

    public bool IncludesFile(string path)
    {
        return Path.GetExtension(path)?.ToLowerInvariant() switch
        {
            ".epub" => Formats.Contains((int)CwaFormat.EPUB) ||
                       (path.EndsWith(".kepub.epub", StringComparison.OrdinalIgnoreCase) && Formats.Contains((int)CwaFormat.KEPUB)),
            ".pdf" => Formats.Contains((int)CwaFormat.PDF),
            ".kepub" => Formats.Contains((int)CwaFormat.KEPUB),
            ".mobi" => Formats.Contains((int)CwaFormat.MOBI),
            ".azw" => Formats.Contains((int)CwaFormat.AZW),
            ".azw3" => Formats.Contains((int)CwaFormat.AZW3),
            _ => false
        };
    }

    public NzbDroneValidationResult Validate() => new NzbDroneValidationResult(Validator.Validate(this));
}
