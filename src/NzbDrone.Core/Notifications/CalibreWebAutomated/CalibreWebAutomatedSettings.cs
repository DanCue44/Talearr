using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace NzbDrone.Core.Notifications.CalibreWebAutomated;

public class CalibreWebAutomatedSettingsValidator : AbstractValidator<CalibreWebAutomatedSettings>
{
    public CalibreWebAutomatedSettingsValidator()
    {
        RuleFor(c => c.IngestFolder).IsValidPath();
    }
}

public class CalibreWebAutomatedSettings : IProviderConfig
{
    private static readonly CalibreWebAutomatedSettingsValidator Validator = new CalibreWebAutomatedSettingsValidator();

    [FieldDefinition(0, Label = "Ingest Folder", Type = FieldType.Path, HelpText = "CWA's ingest folder as seen by Talearr. Use a dedicated folder outside your library. Talearr copies imported EPUBs here for CWA to process.")]
    public string IngestFolder { get; set; }

    public NzbDroneValidationResult Validate() => new NzbDroneValidationResult(Validator.Validate(this));
}
