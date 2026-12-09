using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Chaptarr.Core.Test.Talearr.ReaderHandoff;
using Chaptarr.Core.Test.Talearr.Recordings;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Books;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Notifications.ReaderFolder;
using NzbDrone.Core.Talearr.ReaderHandoff;

namespace Chaptarr.Core.Test.Notifications;

// Talearr: the Reader Folder connection (#11, first built by TuSKan as a CWA connector) on top of
// the reader hand-off engine and its delivery log in talearr.db.
[TestFixture]
public class ReaderFolderFixture
{
    private TalearrTestFolder _dbFolder;
    private TalearrReaderHandoffStore _store;
    private TalearrReaderHandoffService _engine;
    private string _root;
    private string _library;
    private string _ingest;

    [SetUp]
    public void SetUp()
    {
        _dbFolder = new TalearrTestFolder();
        _store = new TalearrReaderHandoffStore(_dbFolder.CreateDatabase(), LogManager.GetCurrentClassLogger());
        _engine = new TalearrReaderHandoffService(null, new FakeKepubify(), LogManager.GetCurrentClassLogger(), _store, new FakeEventAggregator());

        _root = Directory.CreateTempSubdirectory("talearr-reader-folder-").FullName;
        _library = Directory.CreateDirectory(Path.Combine(_root, "library")).FullName;
        _ingest = Directory.CreateDirectory(Path.Combine(_root, "ingest")).FullName;
    }

    [TearDown]
    public void TearDown()
    {
        _dbFolder.Dispose();
        Directory.Delete(_root, true);
    }

    [Test]
    public void advertises_import_support_and_tests_the_folder_without_delivering_a_book()
    {
        var provider = Provider();
        Assert.That(provider.SupportsOnReleaseImport, Is.True);
        Assert.That(provider.SupportsOnGrab, Is.False);
        Assert.That(provider.Test().IsValid, Is.True);
        Assert.That(Directory.GetFileSystemEntries(_ingest), Is.Empty);

        foreach (var invalid in new[] { "", Path.Combine(_root, "missing") })
        {
            var result = Provider(folder: invalid).Test();
            Assert.That(result.Errors.Select(f => f.PropertyName), Does.Contain(nameof(ReaderFolderSettings.Folder)));
        }
    }

    [Test]
    public void copies_only_epub_ebooks_by_default_and_keeps_an_independent_library_copy()
    {
        var epub = LibraryFile(1, "book.EPUB", "original");

        Provider().OnReleaseImport(Message(epub, LibraryFile(2, "book.pdf", "pdf"), LibraryFile(3, "book.m4b", "audio")));

        var copy = Directory.GetFiles(_ingest).Single();
        Assert.That(Path.GetFileName(copy), Is.EqualTo("book.EPUB"));
        File.WriteAllText(copy, "processed");
        Assert.That(File.ReadAllText(epub.Path), Is.EqualTo("original"));
    }

    [Test]
    public void connections_saved_without_formats_default_to_epub()
    {
        var settings = NzbDrone.Common.Serializer.Json.Deserialize<ReaderFolderSettings>("{}");
        Assert.That(settings.Formats, Is.EqualTo(new[] { (int)TalearrReaderFormat.EPUB }));
    }

    [TestCase(TalearrReaderFormat.EPUB, "book.EPUB", "kobo.KEPUB.ePuB")]
    [TestCase(TalearrReaderFormat.KEPUB, "book.KePuB", "kobo.KEPUB.ePuB")]
    [TestCase(TalearrReaderFormat.MOBI, "book.Mobi")]
    [TestCase(TalearrReaderFormat.AZW, "book.AzW")]
    [TestCase(TalearrReaderFormat.AZW3, "book.AzW3")]
    [TestCase(TalearrReaderFormat.PDF, "book.PDF")]
    public void delivers_only_files_matching_the_selected_format(TalearrReaderFormat format, params string[] expected)
    {
        var provider = Provider(formats: new[] { (int)format });
        var names = new[] { "book.EPUB", "book.KePuB", "kobo.KEPUB.ePuB", "book.Mobi", "book.AzW", "book.AzW3", "book.PDF", "book.cbz" };
        var id = 10;

        provider.OnReleaseImport(Message(names.Select(name => LibraryFile(id++, name, name)).ToArray()));

        Assert.That(Directory.GetFiles(_ingest).Select(Path.GetFileName), Is.EquivalentTo(expected));
    }

    [Test]
    public void requires_at_least_one_supported_format()
    {
        var settings = new ReaderFolderSettings { Folder = _ingest };

        foreach (var invalid in new[] { Array.Empty<int>(), new[] { 999 } })
        {
            settings.Formats = invalid;
            Assert.That(settings.Validate().IsValid, Is.False);
        }
    }

    [Test]
    public void a_replay_after_the_reader_took_the_copy_is_not_sent_again_but_an_upgrade_is()
    {
        var file = LibraryFile(5, "book.epub", "first");
        var message = Message(file);

        Provider().OnReleaseImport(message);
        File.Delete(Directory.GetFiles(_ingest).Single());

        Provider().OnReleaseImport(message);
        Assert.That(Directory.GetFiles(_ingest), Is.Empty);

        File.WriteAllText(file.Path, "a newer edition");
        Provider().OnReleaseImport(message);
        Assert.That(File.ReadAllText(Directory.GetFiles(_ingest).Single()), Is.EqualTo("a newer edition"));
    }

    [Test]
    public void each_folder_gets_its_own_copy_and_records()
    {
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        var message = Message(LibraryFile(6, "book.epub", "first"));

        Provider(id: 1).OnReleaseImport(message);
        Provider(id: 2, folder: other).OnReleaseImport(message);

        Assert.That(File.ReadAllText(Path.Combine(_ingest, "book.epub")), Is.EqualTo("first"));
        Assert.That(File.ReadAllText(Path.Combine(other, "book.epub")), Is.EqualTo("first"));
        Assert.That(_store.Get(6, 1), Is.Not.Null);
        Assert.That(_store.Get(6, 2), Is.Not.Null);
    }

    [Test]
    public void keeps_an_unrelated_file_with_the_same_name()
    {
        var existing = Path.Combine(_ingest, "book.epub");
        File.WriteAllText(existing, "unrelated");

        Provider().OnReleaseImport(Message(LibraryFile(7, "book.epub", "import")));

        Assert.That(File.ReadAllText(existing), Is.EqualTo("unrelated"));
        Assert.That(Directory.GetFiles(_ingest, "*.epub").Select(File.ReadAllText), Is.EquivalentTo(new[] { "unrelated", "import" }));
    }

    [Test]
    public void refuses_a_folder_that_holds_the_library_files()
    {
        var inside = LibraryFile(8, "book.epub", "x");

        Assert.That(() => Provider(folder: _library).OnReleaseImport(Message(inside)), Throws.InstanceOf<IOException>());
    }

    [Test]
    public void the_old_reader_hand_off_setting_becomes_a_connection_and_keeps_its_records()
    {
        var legacy = new LegacySettings(new TalearrReaderHandoffSettings { Enabled = true, Path = _ingest, AuthorFolder = true, ConvertToKepub = true });
        var factory = DispatchProxy.Create<INotificationFactory, NotificationFactoryProxy>();
        var file = LibraryFile(9, "book.epub", "sent before");

        _engine.HandOff(new Author { Name = "A" }, new[] { file }, legacy.Get());
        File.Delete(Directory.GetFiles(_ingest, "*", SearchOption.AllDirectories).Single());

        var definition = new TalearrReaderHandoffMigration(legacy, factory, _store, LogManager.GetCurrentClassLogger()).Migrate();

        var settings = (ReaderFolderSettings)definition.Settings;
        Assert.That(definition.Implementation, Is.EqualTo(nameof(ReaderFolder)));
        Assert.That(definition.OnReleaseImport && definition.OnUpgrade, Is.True);
        Assert.That(settings.Folder, Is.EqualTo(_ingest));
        Assert.That(settings.AuthorFolder && settings.ConvertToKepub, Is.True);
        Assert.That(settings.Formats.Count(), Is.EqualTo(Enum.GetValues(typeof(TalearrReaderFormat)).Length));
        Assert.That(legacy.Get().Enabled, Is.False);
        Assert.That(_store.Get(9, 0), Is.Null);
        Assert.That(_store.Get(9, definition.Id), Is.Not.Null);

        // The book sent by the old setting is not sent again by the connection.
        Provider(id: definition.Id).OnReleaseImport(Message(file));
        Assert.That(Directory.GetFiles(_ingest, "*", SearchOption.AllDirectories), Is.Empty);

        // A second start finds the setting off and changes nothing.
        Assert.That(new TalearrReaderHandoffMigration(legacy, factory, _store, LogManager.GetCurrentClassLogger()).Migrate(), Is.Null);
    }

    private BookFile LibraryFile(int id, string name, string contents)
    {
        var path = Path.Combine(_library, name);
        File.WriteAllText(path, contents);
        return new BookFile { Id = id, Path = path };
    }

    private ReaderFolder Provider(int id = 1, string folder = null, int[] formats = null)
    {
        var settings = new ReaderFolderSettings { Folder = folder ?? _ingest };
        if (formats != null)
        {
            settings.Formats = formats;
        }

        return new ReaderFolder(_engine)
        {
            Definition = new NotificationDefinition { Id = id, Settings = settings }
        };
    }

    private static BookDownloadMessage Message(params BookFile[] files) => new BookDownloadMessage
    {
        Author = new Author { Name = "A" },
        BookFiles = files.ToList(),
        OldFiles = new List<BookFile>()
    };

    private sealed class LegacySettings : ITalearrReaderHandoffSettingsService
    {
        private TalearrReaderHandoffSettings _settings;

        public LegacySettings(TalearrReaderHandoffSettings settings) => _settings = settings;

        public TalearrReaderHandoffSettings Get() => _settings.Clone();

        public TalearrReaderHandoffSettings Save(TalearrReaderHandoffSettings settings)
        {
            _settings = settings.Clone();
            return Get();
        }
    }

    public class NotificationFactoryProxy : DispatchProxy
    {
        private readonly List<NotificationDefinition> _definitions = new List<NotificationDefinition>();

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            switch (targetMethod.Name)
            {
                case "All":
                    return _definitions.ToList();
                case "Create":
                    var definition = (NotificationDefinition)args[0];
                    definition.Id = 40 + _definitions.Count;
                    _definitions.Add(definition);
                    return definition;
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }
}
