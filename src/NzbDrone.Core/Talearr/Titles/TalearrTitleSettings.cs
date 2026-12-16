using System;
using NLog;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Talearr.Titles
{
    public class TalearrTitleSettingsChangedEvent : IEvent
    {
    }

    public sealed class TalearrTitleSettings
    {
        // Off by default: titles stay as the metadata gives them.
        public bool CleanSeriesFromTitles { get; set; }

        // #29: on by default. Series Hardcover lists more than once for an author under the same
        // name show as one series. Off keeps each Hardcover series as its own group.
        public bool JoinSameNameSeries { get; set; } = true;

        public static TalearrTitleSettings Default => new TalearrTitleSettings();

        public TalearrTitleSettings Clone()
        {
            return new TalearrTitleSettings
            {
                CleanSeriesFromTitles = CleanSeriesFromTitles,
                JoinSameNameSeries = JoinSameNameSeries
            };
        }
    }

    public interface ITalearrTitleSettingsService
    {
        TalearrTitleSettings Get();
        TalearrTitleSettings Save(TalearrTitleSettings settings);

        // #29: the one-time System > Status notice about joined series shows until Settings >
        // Metadata is opened (the only page that reads these settings) or saved.
        bool SeriesJoinNoticeSeen();
        void MarkSeriesJoinNoticeSeen();
    }

    // Talearr: talearr.titles.* rows in the existing Config table. No schema change.
    public class TalearrTitleSettingsService : ITalearrTitleSettingsService
    {
        public const string CleanSeriesKey = "talearr.titles.cleanseries";
        public const string JoinSeriesKey = "talearr.series.joinsamename";
        public const string JoinNoticeKey = "talearr.series.joinnoticeseen";

        private readonly IConfigRepository _repository;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;
        private readonly object _lock = new object();
        private TalearrTitleSettings _cached;
        private bool? _noticeSeen;

        public TalearrTitleSettingsService(IConfigRepository repository, Logger logger, IEventAggregator eventAggregator = null)
        {
            _repository = repository;
            _logger = logger;
            _eventAggregator = eventAggregator;
        }

        public TalearrTitleSettings Get()
        {
            lock (_lock)
            {
                _cached ??= Load();
                return _cached.Clone();
            }
        }

        public TalearrTitleSettings Save(TalearrTitleSettings settings)
        {
            settings ??= TalearrTitleSettings.Default;
            TalearrTitleSettings saved;

            lock (_lock)
            {
                _repository.Upsert(CleanSeriesKey, settings.CleanSeriesFromTitles ? "true" : "false");
                _repository.Upsert(JoinSeriesKey, settings.JoinSameNameSeries ? "true" : "false");
                _repository.Upsert(JoinNoticeKey, "true");
                _noticeSeen = true;
                _logger.Info("Talearr title settings saved: cleanSeriesFromTitles={0}, joinSameNameSeries={1}", settings.CleanSeriesFromTitles, settings.JoinSameNameSeries);

                _cached = Load();
                saved = _cached.Clone();
            }

            _eventAggregator?.PublishEvent(new TalearrTitleSettingsChangedEvent());
            return saved;
        }

        public void MarkSeriesJoinNoticeSeen()
        {
            if (SeriesJoinNoticeSeen())
            {
                return;
            }

            lock (_lock)
            {
                try
                {
                    _repository.Upsert(JoinNoticeKey, "true");
                    _noticeSeen = true;
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to save Talearr setting {0}", JoinNoticeKey);
                    return;
                }
            }

            _eventAggregator?.PublishEvent(new TalearrTitleSettingsChangedEvent());
        }

        public bool SeriesJoinNoticeSeen()
        {
            lock (_lock)
            {
                if (_noticeSeen == null)
                {
                    try
                    {
                        _noticeSeen = bool.TryParse(_repository.Get(JoinNoticeKey)?.Value?.Trim(), out var seen) && seen;
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Unable to read Talearr setting {0}", JoinNoticeKey);
                        return true;
                    }
                }

                return _noticeSeen.Value;
            }
        }

        private TalearrTitleSettings Load()
        {
            var settings = TalearrTitleSettings.Default;

            try
            {
                if (bool.TryParse(_repository.Get(CleanSeriesKey)?.Value?.Trim(), out var clean))
                {
                    settings.CleanSeriesFromTitles = clean;
                }

                if (bool.TryParse(_repository.Get(JoinSeriesKey)?.Value?.Trim(), out var join))
                {
                    settings.JoinSameNameSeries = join;
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to read Talearr setting {0}, using the default", CleanSeriesKey);
            }

            return settings;
        }
    }
}
