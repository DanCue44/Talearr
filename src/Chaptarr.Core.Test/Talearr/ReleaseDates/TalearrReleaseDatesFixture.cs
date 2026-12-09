using System;
using System.Collections.Generic;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Talearr.ReleaseDates;

namespace Chaptarr.Core.Test.Talearr.ReleaseDates
{
    [TestFixture]
    public class TalearrReleaseDatesFixture
    {
        private static readonly DateTime EbookDate = new DateTime(2026, 7, 29, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime AudiobookDate = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);

        private static Book Audiobook(params Edition[] editions)
        {
            return new Book { Id = 15915, MediaType = BookMediaType.Audiobook, ReleaseDate = EbookDate, Editions = new List<Edition>(editions) };
        }

        [Test]
        public void an_audiobook_book_is_out_on_its_audiobook_editions_date()
        {
            var book = Audiobook(new Edition { Id = 467210, Monitored = true, IsEbook = false, ReleaseDate = AudiobookDate });

            Assert.That(TalearrReleaseDates.AvailableDate(book), Is.EqualTo(AudiobookDate));
            Assert.That(TalearrReleaseDates.IsReleased(book, new DateTime(2026, 12, 8, 23, 0, 0, DateTimeKind.Utc)), Is.False);
            Assert.That(TalearrReleaseDates.IsReleased(book, AudiobookDate), Is.True);
        }

        [Test]
        public void an_audiobook_edition_out_before_the_book_date_counts_too()
        {
            var early = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
            var book = Audiobook(new Edition { Id = 1, Monitored = true, ReleaseDate = early });

            Assert.That(TalearrReleaseDates.AvailableDate(book), Is.EqualTo(early));
        }

        [Test]
        public void the_earliest_monitored_audiobook_edition_wins()
        {
            var book = Audiobook(
                new Edition { Id = 1, Monitored = true, ReleaseDate = AudiobookDate },
                new Edition { Id = 2, Monitored = true, ReleaseDate = AudiobookDate.AddDays(-3) });

            Assert.That(TalearrReleaseDates.AvailableDate(book), Is.EqualTo(AudiobookDate.AddDays(-3)));
        }

        [Test]
        public void unmonitored_ebook_and_undated_editions_keep_the_book_date()
        {
            var book = Audiobook(
                new Edition { Id = 1, Monitored = false, ReleaseDate = AudiobookDate },
                new Edition { Id = 2, Monitored = true, IsEbook = true, ReleaseDate = AudiobookDate },
                new Edition { Id = 3, Monitored = true, ReleaseDate = null });

            Assert.That(TalearrReleaseDates.AvailableDate(book), Is.EqualTo(EbookDate));
        }

        [Test]
        public void an_ebook_book_keeps_its_own_date()
        {
            var book = new Book
            {
                MediaType = BookMediaType.Ebook,
                ReleaseDate = EbookDate,
                Editions = new List<Edition> { new Edition { Id = 1, Monitored = true, IsEbook = true, ReleaseDate = AudiobookDate } }
            };

            Assert.That(TalearrReleaseDates.AvailableDate(book), Is.EqualTo(EbookDate));
        }

        [Test]
        public void the_shown_date_is_the_first_monitored_editions()
        {
            var book = Audiobook();
            var editions = new List<Edition>
            {
                new Edition { Id = 9, Monitored = true, ReleaseDate = EbookDate.AddDays(1) },
                new Edition { Id = 4, Monitored = true, ReleaseDate = AudiobookDate },
                new Edition { Id = 2, Monitored = false, ReleaseDate = EbookDate.AddDays(5) }
            };

            Assert.That(TalearrReleaseDates.ShownDate(book, editions), Is.EqualTo(AudiobookDate));
            Assert.That(TalearrReleaseDates.ShownDate(book, new List<Edition>()), Is.EqualTo(EbookDate));
        }
    }
}
