using System;
using System.IO;
using NLog;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Talearr.Look
{
    public static class TalearrLooks
    {
        public const string Classic = "classic";
        public const string New = "new";

        // The folder inside the UI folder that holds the new look's build.
        public const string NewFolder = "new";

        public static string Normalize(string look)
        {
            return string.Equals(look?.Trim(), New, StringComparison.OrdinalIgnoreCase) ? New : Classic;
        }
    }

    public interface ITalearrLookService
    {
        // classic (the default) or new.
        string Get();
        string Save(string look);

        // True when this install carries the new look's files.
        bool IsNewLookAvailable(string classicUiFolder);

        // The folder the web interface is served from: the classic UI folder, or the new look
        // inside it when that is chosen and present.
        string ResolveUiFolder(string classicUiFolder);
    }

    // Talearr: which of the two looks of the web interface this install shows. Both are built
    // into the image (classic in UI, the new look in UI/new); the choice is the row
    // talearr.ui.look in the existing Config table. Classic unless someone picks the new look.
    public class TalearrLookService : ITalearrLookService
    {
        public const string Key = "talearr.ui.look";

        private readonly IConfigRepository _repository;
        private readonly Logger _logger;
        private readonly object _lock = new object();
        private string _cached;

        public TalearrLookService(IConfigRepository repository, Logger logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public string Get()
        {
            lock (_lock)
            {
                return _cached ??= Load();
            }
        }

        public string Save(string look)
        {
            var normalized = TalearrLooks.Normalize(look);

            lock (_lock)
            {
                _repository.Upsert(Key, normalized);
                _cached = normalized;
            }

            _logger.Info("Talearr look saved: {0}", normalized);
            return normalized;
        }

        public bool IsNewLookAvailable(string classicUiFolder)
        {
            return File.Exists(Path.Combine(classicUiFolder, TalearrLooks.NewFolder, "index.html"));
        }

        public string ResolveUiFolder(string classicUiFolder)
        {
            return Get() == TalearrLooks.New && IsNewLookAvailable(classicUiFolder)
                ? Path.Combine(classicUiFolder, TalearrLooks.NewFolder)
                : classicUiFolder;
        }

        private string Load()
        {
            try
            {
                return TalearrLooks.Normalize(_repository.Get(Key)?.Value);
            }
            catch (Exception ex)
            {
                // The interface must load even when the setting cannot be read.
                _logger.Warn(ex, "Talearr: could not read the look setting; showing the classic look");
                return TalearrLooks.Classic;
            }
        }
    }
}
