using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Notifications.ReaderFolder;

namespace NzbDrone.Core.Talearr.ReaderHandoff
{
    // Talearr: the Reader hand-off setting (Settings > Conversion) became a Reader Folder connection
    // in Settings > Connect. On the first start after the update, a hand-off that is on is turned into
    // a connection with the same folder and options, its delivery records move with it (so nothing is
    // sent twice), and the old setting is switched off.
    public class TalearrReaderHandoffMigration : IHandle<ApplicationStartedEvent>
    {
        private readonly ITalearrReaderHandoffSettingsService _legacySettings;
        private readonly INotificationFactory _notificationFactory;
        private readonly ITalearrReaderHandoffStore _store;
        private readonly Logger _logger;

        public TalearrReaderHandoffMigration(ITalearrReaderHandoffSettingsService legacySettings,
                                             INotificationFactory notificationFactory,
                                             ITalearrReaderHandoffStore store,
                                             Logger logger)
        {
            _legacySettings = legacySettings;
            _notificationFactory = notificationFactory;
            _store = store;
            _logger = logger;
        }

        public void Handle(ApplicationStartedEvent message)
        {
            try
            {
                Migrate();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Talearr: could not move the Reader hand-off setting to Settings > Connect; it keeps working as it is");
            }
        }

        public NotificationDefinition Migrate()
        {
            var legacy = _legacySettings.Get();

            if (!legacy.IsActive)
            {
                return null;
            }

            var folder = legacy.Path.Trim();
            var existing = _notificationFactory.All()
                .FirstOrDefault(d => d.Implementation == nameof(ReaderFolder) &&
                                     d.Settings is ReaderFolderSettings s &&
                                     string.Equals(s.Folder?.Trim(), folder, StringComparison.Ordinal));

            var definition = existing ?? _notificationFactory.Create(new NotificationDefinition
            {
                Name = "Reader Folder",
                Implementation = nameof(ReaderFolder),
                ConfigContract = nameof(ReaderFolderSettings),
                OnReleaseImport = true,
                OnUpgrade = true,
                Tags = new HashSet<int>(),
                Settings = new ReaderFolderSettings
                {
                    Folder = folder,
                    AuthorFolder = legacy.AuthorFolder,
                    ConvertToKepub = legacy.ConvertToKepub,

                    // The old setting copied every ebook format.
                    Formats = Enum.GetValues(typeof(TalearrReaderFormat)).Cast<int>().ToList()
                }
            });

            _store.Retarget(0, definition.Id);

            legacy.Enabled = false;
            _legacySettings.Save(legacy);

            _logger.Info("Talearr: Reader hand-off to '{0}' is now the Reader Folder connection '{1}' in Settings > Connect", folder, definition.Name);

            return definition;
        }
    }
}
