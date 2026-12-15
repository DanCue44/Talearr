using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Talearr.Catalog;

namespace Chaptarr.Core.Test.Talearr.Catalog
{
    [TestFixture]
    public class TalearrListingCopyRepairFixture
    {
        private static Book Local(int id, string title, string hc, BookMediaType mediaType = BookMediaType.Audiobook)
        {
            return new Book { Id = id, Title = title, HardcoverBookId = hc, BaseBookId = hc, MediaType = mediaType, Editions = new List<Edition>() };
        }

        // The server's book after the mapper folded the listing into it: the listing's id is an alias
        private static Book Remote(string title, string hc, params string[] aliases)
        {
            return new Book
            {
                Title = title,
                HardcoverBookId = hc,
                BaseBookId = hc,
                MediaType = BookMediaType.Audiobook,
                RemoteProviderIds = new HashSet<string>(new[] { hc }.Concat(aliases)),
                Editions = new List<Edition>()
            };
        }

        [Test]
        public void a_row_added_for_a_listing_is_merged_into_the_books_own_row()
        {
            // Issue #17: the listing row holds the file after the 0.18.84 refresh, the book's row is Missing
            var book = Local(4107, "On the Shoulders of Titans", "hc:446559");
            var listing = Local(22190, "On The Shoulders of Titans: Arcane Ascension, Book 2", "hc:3190956");
            var other = Local(1, "Sufficiently Advanced Magic", "hc:445659");

            var pairs = TalearrListingCopyRepair.FindPairs(
                new[] { book, listing, other },
                new[] { Remote("On the Shoulders of Titans", "hc:446559", "hc:3190956"), Remote("Sufficiently Advanced Magic", "hc:445659") },
                _ => false);

            Assert.That(pairs.Count, Is.EqualTo(1));
            Assert.That(pairs[0].Target.Id, Is.EqualTo(4107));
            Assert.That(pairs[0].Source.Id, Is.EqualTo(22190));
        }

        [Test]
        public void a_listing_titled_like_a_duplicate_is_merged_too()
        {
            var pairs = TalearrListingCopyRepair.FindPairs(
                new[] { Local(12725, "The Land: Monsters", "hc:446372"), Local(22209, "The Land: Monsters: A LitRPG Saga", "hc:3190972") },
                new[] { Remote("The Land: Monsters", "hc:446372", "hc:3190972") },
                _ => false);

            Assert.That(pairs.Select(p => (p.Target.Id, p.Source.Id)), Is.EqualTo(new[] { (12725, 22209) }));
        }

        [Test]
        public void a_pinned_row_is_never_merged()
        {
            var pairs = TalearrListingCopyRepair.FindPairs(
                new[] { Local(1, "On the Shoulders of Titans", "hc:446559"), Local(2, "On The Shoulders of Titans: Arcane Ascension, Book 2", "hc:3190956") },
                new[] { Remote("On the Shoulders of Titans", "hc:446559", "hc:3190956") },
                book => book.Id == 2);

            Assert.That(pairs, Is.Empty);
        }

        [Test]
        public void a_row_whose_title_is_not_the_books_title_with_more_after_it_is_left_alone()
        {
            // "Bound (Unabridged)" style folds keep the refresh's own duplicate rules
            var pairs = TalearrListingCopyRepair.FindPairs(
                new[] { Local(1, "Moderation", "hc:1"), Local(2, "Moderation Unbound", "hc:2"), Local(3, "Other", "hc:3") },
                new[] { Remote("Moderation", "hc:1", "hc:3") },
                _ => false);

            Assert.That(pairs, Is.Empty);
        }

        [Test]
        public void rows_of_another_media_type_or_without_an_alias_match_are_left_alone()
        {
            var pairs = TalearrListingCopyRepair.FindPairs(
                new[]
                {
                    Local(1, "On the Shoulders of Titans", "hc:446559"),
                    Local(2, "On The Shoulders of Titans: Arcane Ascension, Book 2", "hc:3190956", BookMediaType.Ebook),
                    Local(3, "On the Shoulders of Titans: A Novel of Something", "hc:999")
                },
                new[] { Remote("On the Shoulders of Titans", "hc:446559", "hc:3190956") },
                _ => false);

            Assert.That(pairs, Is.Empty);
        }

        [Test]
        public void without_the_books_own_row_nothing_is_merged()
        {
            // Only the listing row exists: the refresh updates it in place from the server's book
            var pairs = TalearrListingCopyRepair.FindPairs(
                new[] { Local(2, "On The Shoulders of Titans: Arcane Ascension, Book 2", "hc:3190956"), Local(3, "Other", "hc:3") },
                new[] { Remote("On the Shoulders of Titans", "hc:446559", "hc:3190956") },
                _ => false);

            Assert.That(pairs, Is.Empty);
        }
    }
}
