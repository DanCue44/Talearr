using System;
using NzbDrone.Core.Books;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Talearr.Metadata.Source;
using NzbDrone.Core.Talearr.Titles;

namespace NzbDrone.Core.HealthCheck.Checks
{
    // Talearr #29: a one-time System > Status notice after 0.18.87 that series Hardcover lists more
    // than once for an author under the same name now show as one series, and where to turn that
    // off. It goes away once Settings > Metadata is opened. Shown only with Talearr as the
    // metadata source (the only source that joins series) and to libraries that have authors, so
    // a new install does not see it.
    // English text on purpose: it is Talearr-only and stays out of the shared translation files.
    [CheckOn(typeof(TalearrTitleSettingsChangedEvent))]
    [CheckOn(typeof(TalearrMetadataSourceSavedEvent))]
    public class TalearrSeriesJoinNoticeCheck : HealthCheckBase
    {
        public const string Message = "Talearr now shows a series that Hardcover lists more than once for an author under the same name as one series (#29). " +
                                      "To keep them separate, turn off Join Same Name Series in Settings > Metadata. Opening that page hides this notice.";

        private readonly ITalearrTitleSettingsService _settings;
        private readonly IAuthorService _authorService;
        private readonly ITalearrMetadataSourceSettingsService _source;

        public TalearrSeriesJoinNoticeCheck(ITalearrTitleSettingsService settings,
                                            IAuthorService authorService,
                                            ILocalizationService localizationService,
                                            ITalearrMetadataSourceSettingsService source = null)
            : base(localizationService)
        {
            _settings = settings;
            _authorService = authorService;
            _source = source;
        }

        public override HealthCheck Check()
        {
            return ShouldShow(_settings.SeriesJoinNoticeSeen,
                              () => _source?.GetSource() == TalearrMetadataSource.Talearr,
                              () => _authorService.GetAllAuthors().Count > 0)
                ? new HealthCheck(GetType(), HealthCheckResult.Notice, Message, "#join-same-name-series")
                : new HealthCheck(GetType());
        }

        public static bool ShouldShow(Func<bool> noticeSeen, Func<bool> talearrSource, Func<bool> hasAuthors)
        {
            try
            {
                return !noticeSeen() && talearrSource() && hasAuthors();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
