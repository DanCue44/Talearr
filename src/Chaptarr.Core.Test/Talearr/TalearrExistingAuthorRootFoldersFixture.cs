using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Services;

namespace Chaptarr.Core.Test.Talearr
{
    [TestFixture]
    public class TalearrExistingAuthorRootFoldersFixture
    {
        private static MonitoringConfig Requested()
        {
            return new MonitoringConfig
            {
                AudiobookRootFolderPath = "/audiobooks/removed",
                EbookRootFolderPath = "/books/removed"
            };
        }

        [Test]
        public void audiobook_for_an_existing_author_uses_the_authors_folder()
        {
            var author = new Author { AudiobookRootFolderPath = "/audiobooks/current", EbookRootFolderPath = "/books/current" };

            var config = TalearrExistingAuthorRootFolders.Apply(Requested(), author, BookMediaType.Audiobook);

            Assert.That(config.AudiobookRootFolderPath, Is.EqualTo("/audiobooks/current"));
            Assert.That(config.EbookRootFolderPath, Is.EqualTo("/books/removed"), "the other format is left alone");
        }

        [Test]
        public void ebook_for_an_existing_author_uses_the_authors_folder()
        {
            var author = new Author { AudiobookRootFolderPath = "/audiobooks/current", EbookRootFolderPath = "/books/current" };

            var config = TalearrExistingAuthorRootFolders.Apply(Requested(), author, BookMediaType.Ebook);

            Assert.That(config.EbookRootFolderPath, Is.EqualTo("/books/current"));
            Assert.That(config.AudiobookRootFolderPath, Is.EqualTo("/audiobooks/removed"), "the other format is left alone");
        }

        [Test]
        public void author_without_a_folder_for_the_format_keeps_the_requested_one()
        {
            var author = new Author { EbookRootFolderPath = "/books/current" };

            var config = TalearrExistingAuthorRootFolders.Apply(Requested(), author, BookMediaType.Audiobook);

            Assert.That(config.AudiobookRootFolderPath, Is.EqualTo("/audiobooks/removed"));
        }

        [Test]
        public void new_author_keeps_the_requested_folder()
        {
            var config = TalearrExistingAuthorRootFolders.Apply(Requested(), null, BookMediaType.Audiobook);

            Assert.That(config.AudiobookRootFolderPath, Is.EqualTo("/audiobooks/removed"));
        }

        [TestCase("hc:287579", "hc", "287579")]
        [TestCase("GR:12", "gr", "12")]
        [TestCase("287579", null, null)]
        [TestCase("hc:", null, null)]
        [TestCase(null, null, null)]
        public void provider_id_is_split(string providerId, string provider, string id)
        {
            var parts = TalearrExistingAuthorRootFolders.SplitProviderId(providerId);

            Assert.That(parts.Provider, Is.EqualTo(provider));
            Assert.That(parts.Id, Is.EqualTo(id));
        }
    }
}
