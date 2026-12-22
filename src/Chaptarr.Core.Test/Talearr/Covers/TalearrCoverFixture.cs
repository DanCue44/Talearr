using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Net;
using System.Reflection;
using Chaptarr.Core.Test.MediaCover;
using Chaptarr.Core.Test.Talearr.Recordings;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Http;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Events;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Talearr.Covers;
using NzbDrone.Core.Talearr.Metadata;
using NzbDrone.Core.Talearr.MetadataFallback;
using NzbDrone.Core.Talearr.Recordings;
using MediaCoverModel = NzbDrone.Core.MediaCover.MediaCover;

namespace Chaptarr.Core.Test.Talearr.Covers
{
    [TestFixture]
    public class TalearrCoverFixture
    {
        // Address literals, so the tests never look up a host name.
        private const string EditionUrl = "https://93.184.216.34/edition.png";
        private const string PickedUrl = "https://93.184.216.34/picked?id=7";

        private static readonly Logger Log = LogManager.GetLogger("TalearrTest");

        private TalearrTestFolder _folder;
        private TalearrCoverChoiceService _choices;
        private Dictionary<string, object> _answers;
        private List<string> _requests;
        private IHttpClient _http;
        private MediaCoverService _covers;
        private TalearrCoverEditor _editor;
        private TalearrCoverUploadStore _uploads;

        [SetUp]
        public void SetUp()
        {
            _folder = new TalearrTestFolder();
            _choices = new TalearrCoverChoiceService(_folder.CreateDatabase(), Log);
            _answers = new Dictionary<string, object>
            {
                [EditionUrl] = TestImages.Png(400, 600),
                [PickedUrl] = TestImages.Png(300, 300)
            };
            _requests = new List<string>();
            _http = Fake<IHttpClient>((method, args) =>
            {
                var request = (HttpRequest)args[0];
                _requests.Add(request.Url.FullUri);
                var key = _answers.Keys.FirstOrDefault(k => request.Url.FullUri.StartsWith(k, StringComparison.Ordinal));
                return key == null ? throw new WebException("no answer")
                    : _answers[key] is string text ? new HttpResponse(request, new HttpHeader(), text)
                    : new HttpResponse(request, new HttpHeader(), (byte[])_answers[key]);
            });
            _uploads = new TalearrCoverUploadStore(_folder.AppFolderInfo, Disk(), Log);
            _covers = CreateCovers();
            _editor = new TalearrCoverEditor(_choices, _uploads, _covers, Fake<IEventAggregator>((_, _) => null), Log);
        }

        [TearDown]
        public void TearDown()
        {
            _folder.Dispose();
        }

        [Test]
        public void a_choice_should_survive_a_restart_and_go_with_the_book()
        {
            Assert.That(_choices.GetUrl(1), Is.Null);
            Assert.That(_choices.Set(1, PickedUrl), Is.True);
            Assert.That(_choices.Set(2, EditionUrl), Is.True);

            var restarted = new TalearrCoverChoiceService(_folder.CreateDatabase(), Log);
            Assert.That(restarted.GetUrl(1), Is.EqualTo(PickedUrl));

            restarted.Handle(new BookDeletedEvent(new Book { Id = 1 }, false, false));

            Assert.That(restarted.GetUrl(1), Is.Null);
            Assert.That(restarted.GetUrl(2), Is.EqualTo(EditionUrl));
        }

        [Test]
        public void a_picked_cover_should_replace_the_edition_cover_and_stay_after_a_refresh()
        {
            var book = BuildBook(5);
            _covers.EnsureBookCovers(book);
            Assert.That(File.Exists(CoverFile(5, "cover.png")), Is.True);

            Assert.That(_editor.Set(book, PickedUrl), Is.Null);

            // The link has no usable extension and answers with a PNG; the stored file is a real JPEG.
            Assert.That(CoverImageFormats.DetectFormat(File.ReadAllBytes(CoverFile(5, "cover.jpg"))), Is.EqualTo(CoverImageFormats.Jpeg));
            Assert.That(File.Exists(CoverFile(5, "cover-250.jpg")), Is.True);
            Assert.That(File.Exists(CoverFile(5, "cover.png")), Is.False);

            _requests.Clear();
            _covers.EnsureBookCovers(book);
            Assert.That(_requests, Is.Empty);

            var shown = Shown(book);
            Assert.That(shown.RemoteUrl, Is.EqualTo(PickedUrl));
            Assert.That(shown.Url, Does.StartWith("/MediaCover/Books/5/cover.jpg?v="));

            Assert.That(_covers.HasChosenBookCover(5), Is.True);

            // Calibre and the tag writer ask with the edition's extension.
            Assert.That(_covers.GetCoverPath(5, MediaCoverEntity.Book, MediaCoverTypes.Cover, ".png"), Is.EqualTo(CoverFile(5, "cover.jpg")));
        }

        [Test]
        public void a_picked_cover_should_show_on_a_book_without_a_cover_of_its_own()
        {
            var book = BuildBook(5);
            book.Editions[0].Images.Clear();

            Assert.That(_editor.Set(book, PickedUrl), Is.Null);

            var images = new List<MediaCoverModel>();
            _covers.ConvertToLocalUrls(5, MediaCoverEntity.Book, images);
            Assert.That(images.Single().Url, Does.StartWith("/MediaCover/Books/5/cover.jpg?v="));
        }

        [Test]
        public void clearing_should_bring_the_edition_cover_back()
        {
            var book = BuildBook(5);
            _editor.Set(book, PickedUrl);

            Assert.That(_editor.Clear(book), Is.Null);

            Assert.That(File.Exists(CoverFile(5, "cover.jpg")), Is.False);
            Assert.That(Shown(book).Url, Does.StartWith("/MediaCover/Books/5/cover.png?v="));
            Assert.That(_choices.OverridesSidecar(5), Is.True);
        }

        [Test]
        public void another_book_should_not_get_the_picked_cover_for_the_same_edition_image()
        {
            _covers.EnsureBookCovers(BuildBook(5));
            _editor.Set(BuildBook(5), PickedUrl);

            _covers.EnsureBookCovers(BuildBook(6));

            Assert.That(CoverImageFormats.Identify(CoverFile(6, "cover.png")).Height, Is.EqualTo(600));
        }

        [TestCase("")]
        [TestCase("file:///etc/passwd")]
        [TestCase("https://93.184.216.34/missing.jpg")]
        [TestCase("https://93.184.216.34/page")]
        [TestCase("https://93.184.216.34/tiny.png")]
        [TestCase("http://127.0.0.1/cover.png")]
        [TestCase("http://192.168.1.5/cover.png")]
        public void a_link_that_is_not_a_usable_public_image_should_be_refused(string url)
        {
            _answers["https://93.184.216.34/page"] = "<html></html>";
            _answers["https://93.184.216.34/tiny.png"] = TestImages.Png(40, 40);
            _answers["http://127.0.0.1/"] = TestImages.Png(400, 400);
            _answers["http://192.168.1.5/"] = TestImages.Png(400, 400);

            Assert.That(_editor.Set(BuildBook(5), url), Is.Not.Null);
            Assert.That(_choices.GetUrl(5), Is.Null);
        }

        [Test]
        public void an_uploaded_cover_should_show_and_need_no_link()
        {
            var book = BuildBook(5);
            _covers.EnsureBookCovers(book);
            _requests.Clear();

            Assert.That(_editor.SetUpload(book, TestImages.Png(500, 750)), Is.Null);

            Assert.That(_requests, Is.Empty);
            Assert.That(_choices.GetUrl(5), Does.StartWith("upload:5:"));
            Assert.That(CoverImageFormats.Identify(CoverFile(5, "cover.jpg")).Height, Is.EqualTo(750));
            Assert.That(File.Exists(CoverFile(5, "cover-250.jpg")), Is.True);

            var shown = Shown(book);
            Assert.That(shown.Url, Does.StartWith("/MediaCover/Books/5/cover.jpg?v="));
            Assert.That(shown.RemoteUrl, Is.EqualTo(shown.Url), "apps reading remoteUrl must not get the upload token");

            // A second upload replaces the first; the old token no longer reads.
            var first = _choices.GetUrl(5);
            Assert.That(_editor.SetUpload(book, TestImages.Png(600, 900)), Is.Null);
            Assert.That(_uploads.Read(first), Is.Null);
            Assert.That(CoverImageFormats.Identify(CoverFile(5, "cover.jpg")).Height, Is.EqualTo(900));
        }

        [Test]
        public void an_upload_should_go_when_the_cover_changes_or_the_book_is_deleted()
        {
            var book = BuildBook(5);
            _editor.SetUpload(book, TestImages.Png(500, 750));
            var uploadFile = Path.Combine(_folder.Folder, "TalearrCovers", "5.img");
            Assert.That(File.Exists(uploadFile), Is.True);

            Assert.That(_editor.Set(book, PickedUrl), Is.Null);
            Assert.That(File.Exists(uploadFile), Is.False);

            _editor.SetUpload(book, TestImages.Png(500, 750));
            Assert.That(_editor.Clear(book), Is.Null);
            Assert.That(File.Exists(uploadFile), Is.False);
            Assert.That(Shown(book).Url, Does.StartWith("/MediaCover/Books/5/cover.png?v="));

            _editor.SetUpload(book, TestImages.Png(500, 750));
            _uploads.Handle(new BookDeletedEvent(new Book { Id = 5 }, false, false));
            Assert.That(File.Exists(uploadFile), Is.False);
        }

        [Test]
        public void an_upload_that_is_not_a_usable_image_should_be_refused()
        {
            var book = BuildBook(5);

            Assert.That(_editor.SetUpload(book, null), Is.Not.Null);
            Assert.That(_editor.SetUpload(book, System.Text.Encoding.UTF8.GetBytes("<html></html>")), Is.Not.Null);
            Assert.That(_editor.SetUpload(book, TestImages.Png(40, 40)), Is.Not.Null);
            Assert.That(_editor.SetUpload(book, new byte[TalearrCoverUpload.MaximumBytes + 1]), Is.Not.Null);
            Assert.That(_choices.GetUrl(5), Is.Null);
            Assert.That(Directory.Exists(Path.Combine(_folder.Folder, "TalearrCovers")), Is.False);
        }

        [Test]
        public void the_cover_file_next_to_a_book_should_take_an_upload()
        {
            var token = _uploads.Save(5, TestImages.Jpeg(500, 750));
            var path = Path.Combine(_folder.Folder, "cover.jpg");
            var writer = new TalearrSidecarCoverWriter(_http, Disk(), null, Log, _uploads);

            var decision = writer.Decide(new TalearrSidecarImage("cover.jpg", TalearrSidecarCover.ChosenCandidates(token), "Book") { ReplaceLarger = true }, path);

            Assert.That(decision.Verdict, Is.EqualTo(TalearrCoverVerdict.Write));
            Assert.That(decision.Image.Height, Is.EqualTo(750));
            Assert.That(_requests, Is.Empty);
        }

        [Test]
        public void a_picked_cover_should_replace_a_larger_sidecar()
        {
            var path = Path.Combine(_folder.Folder, "cover.jpg");
            File.WriteAllBytes(path, TestImages.Jpeg(2000, 2000));
            var writer = new TalearrSidecarCoverWriter(_http, Disk(), null, Log);
            var candidates = TalearrSidecarCover.ChosenCandidates(PickedUrl);

            Assert.That(writer.Decide(new TalearrSidecarImage("cover.jpg", candidates, "Book"), path).Verdict, Is.EqualTo(TalearrCoverVerdict.KeepExisting));
            Assert.That(writer.Decide(new TalearrSidecarImage("cover.jpg", candidates, "Book") { ReplaceLarger = true }, path).Verdict, Is.EqualTo(TalearrCoverVerdict.Write));
        }

        [Test]
        public void audiobook_search_should_list_editions_audible_and_apple()
        {
            _answers["https://api.audible.com/"] = @"{""products"":[
                {""asin"":""B09HV94D7B"",""title"":""From Beyond"",""authors"":[{""name"":""Jasper T. Scott""}],""product_images"":{""500"":""https://m.media-amazon.com/images/I/91I._SL500_.jpg"",""1024"":""https://m.media-amazon.com/images/I/91I._SL1024_.jpg""}},
                {""asin"":""B000000001"",""title"":""Other"",""authors"":[{""name"":""Someone Else""}],""product_images"":{""500"":""https://m.media-amazon.com/images/I/22._SL500_.jpg""}}]}";
            _answers["https://itunes.apple.com/search?term=From%20Beyond%20Jasper%20T.%20Scott&media=ebook"] = @"{""results"":[{""trackName"":""From Beyond"",""artistName"":""Jasper T. Scott"",""artworkUrl100"":""https://is1-ssl.mzstatic.com/image/thumb/b/cover.jpg/100x100bb.jpg""}]}";
            _answers["https://itunes.apple.com/search?term=From%20Beyond%20Jasper%20T.%20Scott&media=audiobook"] = @"{""results"":[
                {""collectionName"":""Signal"",""artistName"":""Jasper T. Scott & Nathan Hystad"",""artworkUrl100"":""https://is1-ssl.mzstatic.com/image/thumb/a/rm_image.jpg/100x100bb.jpg""},
                {""collectionName"":""No art"",""artistName"":""Jasper T. Scott""}]}";
            var book = BuildBook(5);
            book.Title = "From Beyond (Unabridged)";

            var result = Search().Search(book, "Jasper T. Scott", null);

            Assert.That(result.Term, Is.EqualTo("From Beyond Jasper T. Scott"));
            Assert.That(result.FailedSources, Is.Empty);
            Assert.That(result.Covers.Select(c => c.SourceName), Is.EqualTo(new[] { "This book's editions", "Audible", "Apple Books audiobooks", "Apple Books ebooks" }));
            Assert.That(result.Covers[1].Url, Does.EndWith("91I._SL1024_.jpg"));
            Assert.That(result.Covers[1].PreviewUrl, Does.EndWith("91I._SL300_.jpg"));
            Assert.That(result.Covers[2].Url, Does.EndWith("rm_image.jpg/3000x3000bb.jpg"));
            Assert.That(result.Covers[3].Url, Does.EndWith("cover.jpg/3000x3000bb.jpg"));
        }

        [Test]
        public void ebook_search_should_ask_open_library_and_name_a_source_that_failed()
        {
            var book = BuildBook(5);
            book.MediaType = BookMediaType.Ebook;

            var result = Search().Search(book, "Jasper T. Scott", "something else");

            Assert.That(result.Term, Is.EqualTo("something else"));
            Assert.That(result.FailedSources, Is.EqualTo(new[] { "Apple Books ebooks" }));
            Assert.That(result.Covers.Last().SourceName, Is.EqualTo("Open Library"));
            Assert.That(result.Covers.Last().Url, Is.EqualTo("https://covers.openlibrary.org/b/id/42-L.jpg"));
        }

        private TalearrCoverSearchService Search()
        {
            var openLibrary = Fake<IOpenLibraryClient>((_, _) => new List<OpenLibraryWorkDoc> { new OpenLibraryWorkDoc { Title = "From Beyond", CoverId = 42 } });
            return new TalearrCoverSearchService(new TalearrAudibleClient(_http, Log), openLibrary, _http, null, Log);
        }

        private MediaCoverModel Shown(Book book)
        {
            var images = book.Editions[0].Images.Select(i => new MediaCoverModel(i.CoverType, i.Url)).ToList();
            _covers.ConvertToLocalUrls(book.Id, MediaCoverEntity.Book, images);
            return images.Single();
        }

        private string CoverFile(int bookId, string name)
        {
            return Path.Combine(_folder.Folder, "MediaCover", "Books", bookId.ToString(), name);
        }

        private MediaCoverService CreateCovers()
        {
            return new MediaCoverService(
                null,
                new ImageResizer(Disk(), null),
                null,
                _http,
                Disk(),
                _folder.AppFolderInfo,
                null,
                Fake<IConfigService>((_, _) => null),
                Fake<IConfigFileProvider>((_, _) => string.Empty),
                null,
                Fake<IDeferredCoverService>((_, _) => false),
                Log,
                null,
                _choices,
                _uploads);
        }

        private static IDiskProvider Disk()
        {
            return new LocalDisk();
        }

        private static Book BuildBook(int id)
        {
            return new Book
            {
                Id = id,
                Title = "From Beyond",
                MediaType = BookMediaType.Audiobook,
                Editions = new List<Edition>
                {
                    new Edition
                    {
                        Id = id * 10,
                        Title = "From Beyond",
                        ForeignEditionId = "hc:" + id,
                        Monitored = true,
                        Images = new List<MediaCoverModel> { new MediaCoverModel(MediaCoverTypes.Cover, EditionUrl) }
                    }
                }
            };
        }

        private static T Fake<T>(Func<MethodInfo, object[], object> answer)
            where T : class
        {
            var fake = DispatchProxy.Create<T, FakeProxy>();
            ((FakeProxy)(object)fake).Answer = answer;
            return fake;
        }

        private sealed class LocalDisk : DiskProviderBase
        {
            public LocalDisk()
                : base(new FileSystem())
            {
            }

            public override long? GetAvailableSpace(string path) => null;
            public override void InheritFolderPermissions(string filename)
            {
            }

            public override void SetEveryonePermissions(string filename)
            {
            }

            public override void SetFilePermissions(string path, string mask, string group)
            {
            }

            public override void SetPermissions(string path, string mask, string group)
            {
            }

            public override void CopyPermissions(string sourcePath, string targetPath)
            {
            }

            public override long? GetTotalSize(string path) => null;
            public override bool TryCreateHardLink(string source, string destination) => false;
        }

        public class FakeProxy : DispatchProxy
        {
            public Func<MethodInfo, object[], object> Answer { get; set; }

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return Answer(targetMethod, args);
            }
        }
    }
}
