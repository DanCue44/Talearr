using System.IO;
using System.Linq;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.ThingiProvider.Events;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Talearr.ReaderHandoff;

namespace NzbDrone.Core.HealthCheck.Checks
{
    // Talearr: System > Status warning when the reader hand-off is on but cannot work as set:
    // the watch folder is missing, or Convert to KEPUB is on without kepubify installed.
    // English text on purpose: it is Talearr-only and stays out of the shared translation files.
    [CheckOn(typeof(TalearrReaderHandoffSettingsChangedEvent))]
    [CheckOn(typeof(TalearrReaderHandoffDeliveriesChangedEvent))]
    [CheckOn(typeof(ProviderUpdatedEvent<INotification>))]
    [CheckOn(typeof(ProviderDeletedEvent<INotification>))]
    public class TalearrReaderHandoffCheck : HealthCheckBase
    {
        private readonly ITalearrReaderFolders _folders;
        private readonly ITalearrKepubify _kepubify;
        private readonly ITalearrReaderHandoffStore _store;

        public TalearrReaderHandoffCheck(ITalearrReaderFolders folders,
                                         ITalearrKepubify kepubify,
                                         ILocalizationService localizationService,
                                         ITalearrReaderHandoffStore store = null)
            : base(localizationService)
        {
            _folders = folders;
            _kepubify = kepubify;
            _store = store;
        }

        public override HealthCheck Check()
        {
            var folders = _folders.Active();
            var message = folders.Select(f => GetMessage(f, Directory.Exists, () => _kepubify.FindExecutable() != null)).FirstOrDefault(m => m != null) ??
                          GetFailedMessage(folders.FirstOrDefault(), _store?.GetFailed().Count(f => folders.Any(a => a.Target == f.Target)) ?? 0);

            return message == null
                ? new HealthCheck(GetType())
                : new HealthCheck(GetType(), HealthCheckResult.Warning, message, "#reader-folder");
        }

        public static string GetMessage(TalearrReaderHandoffSettings settings, System.Func<string, bool> folderExists, System.Func<bool> kepubifyInstalled)
        {
            if (settings == null || !settings.IsActive)
            {
                return null;
            }

            if (!folderExists(settings.Path.Trim()))
            {
                return $"Reader folder '{settings.Path}' does not exist, so imported ebooks are not copied to it. Check the path in Settings > Connect and the container's volume mappings.";
            }

            if (settings.ConvertToKepub && !kepubifyInstalled())
            {
                return "Reader folder: Convert to KEPUB is on but kepubify was not found on PATH, so EPUBs are copied unconverted. Install kepubify in the container or turn the option off.";
            }

            return null;
        }

        public static string GetFailedMessage(TalearrReaderHandoffSettings settings, int failedCount)
        {
            if (settings == null || !settings.IsActive || failedCount <= 0)
            {
                return null;
            }

            return failedCount == 1
                ? "Reader folder: 1 ebook could not be copied. Retry it in Settings > Conversion > Reader folder deliveries."
                : $"Reader folder: {failedCount} ebooks could not be copied. Retry them in Settings > Conversion > Reader folder deliveries.";
        }
    }
}
