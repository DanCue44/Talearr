using System;
using System.Collections.Generic;

namespace NzbDrone.Core.Talearr.RemovedSeries
{
    // One series a user removed from an author page, with every provider id it was known by
    // ("hc:41493", "az:B0CT4NYQ7P", "gr:123", "ol:OL1L").
    public sealed class TalearrRemovedSeriesEntry
    {
        public int Id { get; set; }
        public int AuthorId { get; set; }
        public string Title { get; set; }
        public List<string> ProviderIds { get; set; } = new List<string>();
        public DateTime RemovedAt { get; set; }
    }

    public enum TalearrRemoveSeriesStatus
    {
        Removed,
        NotFound,
        NotFromMetadata,
        NarratorCopy,
        NotSaved
    }

    public sealed class TalearrRemoveSeriesResult
    {
        public TalearrRemoveSeriesStatus Status { get; set; }
        public string Message { get; set; }
        public TalearrRemovedSeriesEntry Entry { get; set; }
        public int BooksUnlinked { get; set; }
    }
}
