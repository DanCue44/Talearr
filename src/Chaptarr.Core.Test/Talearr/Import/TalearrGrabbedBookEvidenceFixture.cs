using System.Collections.Generic;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Talearr.GrabPolicy;
using NzbDrone.Core.Talearr.Import;

namespace Chaptarr.Core.Test.Talearr.Import
{
    // A download matched to another book by the same author although its own tags, ASIN, series
    // number or running time say it is the grabbed book (Talearr #20).
    [TestFixture]
    public class TalearrGrabbedBookEvidenceFixture
    {
        private static Book Book(int id, string title, string series = null, string position = null, int? minutes = null, string asin = null, bool omnibus = false, BookMediaType mediaType = BookMediaType.Audiobook)
        {
            return new Book
            {
                Id = id,
                AuthorId = 7,
                Title = title,
                SeriesName = series,
                SeriesPosition = position,
                DurationMinutes = minutes,
                AudibleASIN = asin,
                IsOmnibus = omnibus,
                MediaType = mediaType,
                Editions = new List<Edition>()
            };
        }

        private static LocalBook File(string path, int? seconds = null, string album = null, string title = null, string key = "album")
        {
            var tags = new Dictionary<string, List<string>>();
            if (album != null)
            {
                tags[key] = new List<string> { album };
            }

            if (title != null)
            {
                tags["title"] = new List<string> { title };
            }

            return new LocalBook { Path = path, DurationSeconds = seconds, RawTags = new RawFileTags { AllTags = tags } };
        }

        [Test]
        public void series_number_in_the_album_and_asin_in_the_folder_point_to_the_grabbed_book()
        {
            var grabbed = Book(1, "Rogue Ascension 8", "Rogue Ascension", "8", asin: "B0DTC6GB1C");
            var matched = Book(2, "Rogue Ascension 2", "Rogue Ascension", "2", asin: "B0AAAAAAAA");
            var files = new[] { File("/downloads/Rogue Ascension 8 [B0DTC6GB1C]/01.mp3", 943 * 60, "Rogue Ascension 8") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Hunter Mythos - Rogue Ascension 8"), Is.Not.Null);
        }

        [Test]
        public void series_number_after_the_series_name_beats_book_one()
        {
            var grabbed = Book(1, "Hell Difficulty Tutorial 7", "Hell Difficulty Tutorial", "7", minutes: 1059);
            var matched = Book(2, "Hell Difficulty Tutorial (Book #1)", "Hell Difficulty Tutorial", "1", minutes: 820);
            var files = new[] { File("/downloads/HDT7/HDT7.m4b", 1059 * 60, "Hell Difficulty Tutorial 7: A LitRPG Adventure") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Hell Difficulty Tutorial 7"), Is.Not.Null);
        }

        [Test]
        public void title_tag_names_a_book_inside_an_omnibus()
        {
            var grabbed = Book(1, "The Testimony of Mute Things", "Penric & Desdemona", "12", minutes: 299);
            var matched = Book(2, "Penric's Labors", omnibus: true, minutes: 900);
            var files = new[] { File("/downloads/x/x.m4b", 299 * 60, title: "Testimony of Mute Things") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Lois McMaster Bujold - Testimony of Mute Things"), Is.Not.Null);
        }

        [Test]
        public void title_tag_with_the_series_as_subtitle_names_the_book_not_the_series()
        {
            var grabbed = Book(1, "The Golden Goblin", "Spellmonger", "15");
            var matched = Book(2, "Spellmonger", "Spellmonger", "1");
            var files = new[] { File("/downloads/x/x.m4b", album: "The Golden Goblin: A Spellmonger Novel") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Terry Mancour - The Golden Goblin"), Is.Not.Null);
        }

        [Test]
        public void ebook_title_names_the_main_title()
        {
            var grabbed = Book(1, "Exodus: The Archimedes Engine", mediaType: BookMediaType.Ebook);
            var matched = Book(2, "The Reality Dysfunction", "Night's Dawn", "1", mediaType: BookMediaType.Ebook);
            var files = new[] { File("/downloads/x/Exodus.epub", album: "Exodus", key: "dc:title") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Peter F. Hamilton - Exodus (epub)"), Is.Not.Null);
        }

        [Test]
        public void longer_title_wins_over_the_book_named_after_the_series()
        {
            var grabbed = Book(1, "Sanctuary 2.0", "Underworld", "7", minutes: 910);
            var matched = Book(2, "Sanctuary", "Underworld", "1", minutes: 700);
            var files = new[] { File("/downloads/x/x.m4b", 910 * 60, title: "Sanctuary 2.0: Underworld, Book 7") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Sanctuary 2.0"), Is.Not.Null);
        }

        [Test]
        public void running_time_alone_points_to_the_grabbed_book()
        {
            var grabbed = Book(1, "Arcane Cultivator 3", "Arcane Cultivator", "3", minutes: 563);
            var matched = Book(2, "Arcane Cultivator", "Arcane Cultivator", "1", minutes: 610);
            var files = new[] { File("/downloads/x/part1.mp3", 300 * 60), File("/downloads/x/part2.mp3", 264 * 60) };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Arcane Cultivator"), Is.EqualTo("its running time"));
        }

        [Test]
        public void files_that_name_the_matched_book_stay_with_it()
        {
            var grabbed = Book(1, "Rogue Ascension 8", "Rogue Ascension", "8");
            var matched = Book(2, "Rogue Ascension 2", "Rogue Ascension", "2");
            var files = new[] { File("/downloads/x/x.m4b", album: "Rogue Ascension 2") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Rogue Ascension 8"), Is.Null);
        }

        [Test]
        public void asin_of_the_matched_book_keeps_the_match()
        {
            var grabbed = Book(1, "Rogue Ascension 8", "Rogue Ascension", "8", asin: "B0DTC6GB1C");
            var matched = Book(2, "Rogue Ascension 2", "Rogue Ascension", "2", asin: "B0AAAAAAAA");
            var files = new[] { File("/downloads/Rogue Ascension [B0AAAAAAAA]/x.m4b", album: "Rogue Ascension") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Rogue Ascension 8"), Is.Null);
        }

        [Test]
        public void running_time_of_the_matched_book_keeps_the_match()
        {
            var grabbed = Book(1, "Arcane Cultivator 3", "Arcane Cultivator", "3", minutes: 563);
            var matched = Book(2, "Arcane Cultivator", "Arcane Cultivator", "1", minutes: 610);
            var files = new[] { File("/downloads/x/x.m4b", 610 * 60) };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Arcane Cultivator 3"), Is.Null);
        }

        [Test]
        public void no_evidence_keeps_the_match()
        {
            var grabbed = Book(1, "Some Book", "Some Series", "4");
            var matched = Book(2, "Other Book", "Some Series", "1");
            var files = new[] { File("/downloads/x/x.m4b") };

            Assert.That(TalearrGrabbedBookEvidence.PointsToGrabbedBook(grabbed, matched, files, "Author - Audiobook"), Is.Null);
        }

        [TestCase("Hell Difficulty Tutorial 7 [B0HSK7KQB8]", "Hell Difficulty Tutorial 7", "7", true)]
        [TestCase("Shirtaloon - Rogue Ascension Book 8 (2025) 64kbps", "Rogue Ascension", "8", true)]
        [TestCase("Rogue Ascension 2", "Rogue Ascension", "8", false)]
        [TestCase("Lois McMaster Bujold - Testimony of Mute Things", "The Testimony of Mute Things", null, true)]
        [TestCase("Spellmonger 1", "The Golden Goblin", "15", false)]
        public void release_names_book(string release, string title, string position, bool expected)
        {
            var book = Book(1, title, null, position);

            Assert.That(TalearrGrabbedBookEvidence.ReleaseNamesBook(release, book), Is.EqualTo(expected));
        }

        [Test]
        public void wrong_book_reason_is_recognised()
        {
            var reason = ImportRejectionClassifier.ClassifyMessage(
                "Completed download was grabbed for 'Rogue Ascension 8' (BookId 3, work hc:1), but import matched 'Rogue Ascension 2' (BookId 4, work hc:2).");

            Assert.That(ImportRejectionClassifier.IsWrongBookReason(reason), Is.True);
            Assert.That(ImportRejectionClassifier.IsWrongBookReason("release is in German, not English"), Is.False);
        }
    }
}
