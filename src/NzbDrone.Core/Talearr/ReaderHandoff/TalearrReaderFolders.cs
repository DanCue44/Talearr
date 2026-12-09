using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Notifications.ReaderFolder;

namespace NzbDrone.Core.Talearr.ReaderHandoff
{
    public interface ITalearrReaderFolders
    {
        // Every folder imported ebooks are copied to: each Reader Folder connection with On
        // Release Import on, and the old Reader hand-off setting while it is still on.
        List<TalearrReaderHandoffSettings> Active();

        // The settings for one delivery record's target, or null when that folder is gone or off.
        TalearrReaderHandoffSettings ForTarget(int target);
    }

    public class TalearrReaderFolders : ITalearrReaderFolders
    {
        private readonly INotificationFactory _notificationFactory;
        private readonly ITalearrReaderHandoffSettingsService _legacySettings;
        private readonly Logger _logger;

        public TalearrReaderFolders(INotificationFactory notificationFactory,
                                    ITalearrReaderHandoffSettingsService legacySettings,
                                    Logger logger)
        {
            _notificationFactory = notificationFactory;
            _legacySettings = legacySettings;
            _logger = logger;
        }

        public List<TalearrReaderHandoffSettings> Active()
        {
            var folders = new List<TalearrReaderHandoffSettings>();
            var legacy = _legacySettings.Get();

            if (legacy.IsActive)
            {
                folders.Add(legacy);
            }

            try
            {
                folders.AddRange(_notificationFactory.All()
                    .Where(d => d.Implementation == nameof(ReaderFolder) && d.OnReleaseImport && d.Settings is ReaderFolderSettings)
                    .Select(d => ((ReaderFolderSettings)d.Settings).ToHandoffSettings(d.Id))
                    .Where(s => s.IsActive));
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Talearr: could not read the Reader Folder connections");
            }

            return folders;
        }

        public TalearrReaderHandoffSettings ForTarget(int target)
        {
            return Active().FirstOrDefault(s => s.Target == target);
        }
    }
}
