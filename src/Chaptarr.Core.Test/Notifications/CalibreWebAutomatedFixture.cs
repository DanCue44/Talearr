using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Notifications.CalibreWebAutomated;
using NzbDrone.Core.Talearr.ReaderHandoff;

namespace Chaptarr.Core.Test.Notifications;

[TestFixture]
public class CalibreWebAutomatedFixture
{
    private string _root;
    private string _ingest;

    [SetUp]
    public void SetUp()
    {
        _root = Directory.CreateTempSubdirectory("talearr-cwa-").FullName;
        _ingest = Directory.CreateDirectory(Path.Combine(_root, "ingest")).FullName;
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    [Test]
    public void advertises_import_support_and_tests_the_ingest_folder_without_delivering_a_book()
    {
        var provider = Provider();
        Assert.That(provider.SupportsOnReleaseImport, Is.True);
        Assert.That(provider.SupportsOnGrab, Is.False);
        Assert.That(provider.Test().IsValid, Is.True);
        Assert.That(Directory.GetFileSystemEntries(_ingest), Is.Empty);

        foreach (var invalid in new[] { "", Path.Combine(_root, "missing"), LibraryFile("regular-file", "data").Path })
        {
            var result = Provider(invalid).Test();
            Assert.That(result.Errors.Select(f => f.PropertyName), Does.Contain(nameof(CalibreWebAutomatedSettings.IngestFolder)));
        }
    }

    [Test]
    public void copies_only_imported_epub_ebooks_and_keeps_an_independent_library_copy()
    {
        var epub = LibraryFile("book.EPUB", "original");
        var message = Message(epub, LibraryFile("book.pdf", "pdf"), LibraryFile("book.m4b", "audio", "audiobook"),
            LibraryFile("audio.epub", "audio", "audiobook"));
        message.OldFiles = new List<BookFile> { LibraryFile("replaced.epub", "old") };

        Provider().OnReleaseImport(message);

        var copy = Directory.GetFiles(_ingest).Single();
        Assert.That(Path.GetFileName(copy), Is.EqualTo("book.EPUB"));
        Assert.That(File.ReadAllText(copy), Is.EqualTo("original"));
        File.WriteAllText(copy, "processed");
        Assert.That(File.ReadAllText(epub.Path), Is.EqualTo("original"));
    }

    [Test]
    public void replay_after_cwa_cleanup_skips_delivered_content_but_sends_an_upgrade()
    {
        var file = LibraryFile("book.epub", "first");
        var message = Message(file);
        Parallel.Invoke(() => Provider().OnReleaseImport(message), () => Provider().OnReleaseImport(message));
        File.Delete(Directory.GetFiles(_ingest).Single());

        Provider().OnReleaseImport(message);
        Assert.That(Directory.GetFiles(_ingest), Is.Empty);

        File.WriteAllText(file.Path, "newer");
        Provider().OnReleaseImport(message);
        Assert.That(File.ReadAllText(Directory.GetFiles(_ingest).Single()), Is.EqualTo("newer"));
    }

    [Test]
    public void delivers_independently_to_each_ingest_folder()
    {
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        var message = Message(LibraryFile("book.epub", "first"));
        Provider().OnReleaseImport(message);
        Provider(other).OnReleaseImport(message);
        Assert.That(File.ReadAllText(Path.Combine(other, "book.epub")), Is.EqualTo("first"));
    }

    [Test]
    public void preserves_an_unrelated_file_with_the_same_name()
    {
        var existing = Path.Combine(_ingest, "book.epub");
        File.WriteAllText(existing, "unrelated");

        Provider().OnReleaseImport(Message(LibraryFile("book.epub", "import")));

        Assert.That(File.ReadAllText(existing), Is.EqualTo("unrelated"));
        Assert.That(Directory.GetFiles(_ingest, "*.epub").Select(File.ReadAllText), Is.EquivalentTo(new[] { "unrelated", "import" }));
    }

    [Test]
    public void retry_finishes_interrupted_publication_without_resending_earlier_files()
    {
        var message = Message(LibraryFile("first.epub", "first"), LibraryFile("second.epub", "second"));
        var blocked = Directory.CreateDirectory(Path.Combine(_ingest, "second.epub"));
        Assert.That(() => Provider().OnReleaseImport(message), Throws.InstanceOf<IOException>());
        File.Delete(Path.Combine(_ingest, "first.epub"));
        blocked.Delete();

        Provider().OnReleaseImport(message);

        Assert.That(File.ReadAllText(Directory.GetFiles(_ingest).Single()), Is.EqualTo("second"));
    }

    private BookFile LibraryFile(string name, string contents, string mediaType = "ebook")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, contents);
        return new BookFile { Path = path, MediaType = mediaType };
    }

    private CalibreWebAutomated Provider(string folder = null) => new CalibreWebAutomated(
        new TestFolders(_root), new TalearrReaderHandoffService(null, null, LogManager.GetCurrentClassLogger()))
    {
        Definition = new NotificationDefinition { Settings = new CalibreWebAutomatedSettings { IngestFolder = folder ?? _ingest } }
    };

    private static BookDownloadMessage Message(params BookFile[] files) => new BookDownloadMessage { BookFiles = files.ToList() };

    private sealed record TestFolders(string AppDataFolder) : IAppFolderInfo
    {
        public string TempFolder => AppDataFolder;
        public string StartUpFolder => AppDataFolder;
    }
}
