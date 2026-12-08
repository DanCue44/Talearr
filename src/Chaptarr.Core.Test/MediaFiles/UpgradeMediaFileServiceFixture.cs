using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Books;
using NzbDrone.Core.Books.Calibre;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.RootFolders;

namespace Chaptarr.Core.Test.MediaFiles
{
    [TestFixture]
    public class UpgradeMediaFileServiceFixture
    {
        private class DiskProviderProxy : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return targetMethod?.Name switch
                {
                    nameof(IDiskProvider.GetParentFolder) => Path.GetDirectoryName((string)args[0]),
                    nameof(IDiskProvider.FolderExists) => true,
                    nameof(IDiskProvider.FileExists) => true,
                    nameof(IDiskProvider.FileExistsCanonical) => false,
                    _ => throw new NotImplementedException($"Test proxy does not implement IDiskProvider.{targetMethod?.Name}")
                };
            }
        }

        private sealed class RecordingRecycleBinProvider : IRecycleBinProvider
        {
            public List<string> DeletedFiles { get; } = new();

            public void DeleteFile(string path, string subfolder = "") => DeletedFiles.Add(path);
            public void DeleteFolder(string path) => throw new NotImplementedException();
            public void Empty() => throw new NotImplementedException();
            public void Cleanup() => throw new NotImplementedException();
        }

        private class MediaFileServiceProxy : DispatchProxy
        {
            public List<BookFile> Deleted { get; } = new();

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod?.Name == nameof(IMediaFileService.Delete))
                {
                    Deleted.Add((BookFile)args[0]);
                    return null;
                }

                throw new NotImplementedException($"Test proxy does not implement IMediaFileService.{targetMethod?.Name}");
            }
        }

        private sealed class StubBookFileMover : IMoveBookFiles
        {
            public bool Moved { get; private set; }

            public BookFile MoveBookFile(BookFile bookFile, LocalBook localBook)
            {
                Moved = true;
                return bookFile;
            }

            public BookFileMovePlan GetOrganizeDestination(BookFile bookFile, Author author, bool moveToCanonicalAuthorFolder, RenameBatchContext renameBatchContext = null) => throw new NotImplementedException();
            public BookFile MoveBookFile(BookFile bookFile, Author author, BookFileMovePlan plan, RenameBatchContext renameBatchContext = null) => throw new NotImplementedException();
            public BookFile CopyBookFile(BookFile bookFile, LocalBook localBook) => throw new NotImplementedException();
            public string GetImportDestinationPath(BookFile bookFile, LocalBook localBook) => throw new NotImplementedException();
        }

        private class RootFolderServiceProxy : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod?.Name == nameof(IRootFolderService.GetBestRootFolder))
                {
                    return new RootFolder { Id = 1, Path = "/books" };
                }

                throw new NotImplementedException($"Test proxy does not implement IRootFolderService.{targetMethod?.Name}");
            }
        }

        private class NoOpProxy<T> : DispatchProxy
            where T : class
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                return targetMethod?.ReturnType == typeof(void)
                    ? null
                    : targetMethod?.ReturnType?.IsValueType == true
                    ? Activator.CreateInstance(targetMethod.ReturnType)
                    : null;
            }
        }

        private class ThrowingProxy<T> : DispatchProxy
            where T : class
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                throw new NotImplementedException($"Test should not call {typeof(T).Name}.{targetMethod?.Name}");
            }
        }

        [Test]
        public void should_not_delete_a_loose_path_match_while_replacing_its_stale_row()
        {
            var stale = new BookFile
            {
                Id = 1,
                Path = "/books/Author/Philosopher’s Stone/Book.m4b"
            };
            var replacement = new BookFile
            {
                Id = 2,
                Path = "/downloads/Book.m4b"
            };
            var author = new Author { Id = 1, Path = "/books/Author" };
            var book = new Book
            {
                Id = 2,
                Author = author,
                BookFiles = new List<BookFile> { stale }
            };
            var localBook = new LocalBook
            {
                Author = author,
                Book = book,
                Path = replacement.Path
            };
            var recycleBin = new RecordingRecycleBinProvider();
            var mediaFileService = DispatchProxy.Create<IMediaFileService, MediaFileServiceProxy>();
            var mediaProxy = (MediaFileServiceProxy)(object)mediaFileService;
            var mover = new StubBookFileMover();
            var subject = new UpgradeMediaFileService(
                recycleBin,
                mediaFileService,
                DispatchProxy.Create<IMetadataTagService, NoOpProxy<IMetadataTagService>>(),
                mover,
                DispatchProxy.Create<IDiskProvider, DiskProviderProxy>(),
                DispatchProxy.Create<IRootFolderService, RootFolderServiceProxy>(),
                DispatchProxy.Create<ICalibreProxy, ThrowingProxy<ICalibreProxy>>(),
                LogManager.GetCurrentClassLogger());

            Assert.DoesNotThrow(() => subject.UpgradeBookFile(replacement, localBook));

            Assert.Multiple(() =>
            {
                Assert.That(recycleBin.DeletedFiles, Is.Empty);
                Assert.That(mediaProxy.Deleted, Is.EqualTo(new[] { stale }));
                Assert.That(mover.Moved, Is.True);
            });
        }

        // Talearr #19: an author with audiobooks and ebooks has its main folder under the
        // audiobook root, so its ebooks were copied into the Calibre library as plain files.
        private sealed class DestinationBookFileMover : IMoveBookFiles
        {
            private readonly string _destination;

            public DestinationBookFileMover(string destination)
            {
                _destination = destination;
            }

            public bool Moved { get; private set; }

            public BookFile MoveBookFile(BookFile bookFile, LocalBook localBook)
            {
                Moved = true;
                return bookFile;
            }

            public string GetImportDestinationPath(BookFile bookFile, LocalBook localBook) => _destination;
            public BookFileMovePlan GetOrganizeDestination(BookFile bookFile, Author author, bool moveToCanonicalAuthorFolder, RenameBatchContext renameBatchContext = null) => throw new NotImplementedException();
            public BookFile MoveBookFile(BookFile bookFile, Author author, BookFileMovePlan plan, RenameBatchContext renameBatchContext = null) => throw new NotImplementedException();
            public BookFile CopyBookFile(BookFile bookFile, LocalBook localBook) => throw new NotImplementedException();
        }

        private class TwoRootFolderServiceProxy : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod?.Name == nameof(IRootFolderService.GetBestRootFolder))
                {
                    return ((string)args[0]).StartsWith("/books")
                        ? new RootFolder { Id = 2, Path = "/books", IsCalibreLibrary = true, CalibreSettings = new CalibreSettings() }
                        : new RootFolder { Id = 1, Path = "/audiobooks" };
                }

                throw new NotImplementedException($"Test proxy does not implement IRootFolderService.{targetMethod?.Name}");
            }
        }

        private class RecordingCalibreProxy : DispatchProxy
        {
            public List<BookFile> Added { get; } = new();
            public List<string> Other { get; } = new();

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod?.Name == nameof(ICalibreProxy.AddAndConvert))
                {
                    Added.Add((BookFile)args[0]);
                    return args[0];
                }

                Other.Add(targetMethod?.Name);
                throw new NotImplementedException($"Test should not call ICalibreProxy.{targetMethod?.Name}");
            }
        }

        private static (UpgradeMediaFileService Subject, DestinationBookFileMover Mover, RecordingCalibreProxy Calibre, RecordingRecycleBinProvider RecycleBin) DualFormatSubject(string destination)
        {
            var recycleBin = new RecordingRecycleBinProvider();
            var mover = new DestinationBookFileMover(destination);
            var calibre = DispatchProxy.Create<ICalibreProxy, RecordingCalibreProxy>();
            var subject = new UpgradeMediaFileService(
                recycleBin,
                DispatchProxy.Create<IMediaFileService, MediaFileServiceProxy>(),
                DispatchProxy.Create<IMetadataTagService, NoOpProxy<IMetadataTagService>>(),
                mover,
                DispatchProxy.Create<IDiskProvider, DiskProviderProxy>(),
                DispatchProxy.Create<IRootFolderService, TwoRootFolderServiceProxy>(),
                calibre,
                LogManager.GetCurrentClassLogger());

            return (subject, mover, (RecordingCalibreProxy)(object)calibre, recycleBin);
        }

        private static LocalBook DualFormatImport(string source, params BookFile[] existing)
        {
            var author = new Author { Id = 1, Path = "/audiobooks/Author" };
            var book = new Book { Id = 2, Author = author, BookFiles = new List<BookFile>(existing) };

            return new LocalBook { Author = author, Book = book, Path = source };
        }

        [Test]
        public void an_ebook_going_to_the_calibre_library_is_added_through_calibre_for_an_author_with_audiobooks()
        {
            var (subject, mover, calibre, _) = DualFormatSubject("/books/Author/Title/Author - Title.epub");
            var ebook = new BookFile { Id = 0, Path = "/downloads/Title.epub" };

            subject.UpgradeBookFile(ebook, DualFormatImport(ebook.Path), copyOnly: true);

            Assert.Multiple(() =>
            {
                Assert.That(calibre.Added, Is.EqualTo(new[] { ebook }));
                Assert.That(mover.Moved, Is.False);
            });
        }

        [Test]
        public void an_audiobook_of_the_same_author_is_still_moved_as_a_plain_file()
        {
            var (subject, mover, calibre, _) = DualFormatSubject("/audiobooks/Author/Title/Title.m4b");
            var audiobook = new BookFile { Id = 0, Path = "/downloads/Title.m4b" };

            subject.UpgradeBookFile(audiobook, DualFormatImport(audiobook.Path));

            Assert.Multiple(() =>
            {
                Assert.That(mover.Moved, Is.True);
                Assert.That(calibre.Added, Is.Empty);
            });
        }

        [Test]
        public void an_ebook_kept_beside_its_audiobook_is_not_sent_to_calibre()
        {
            var (subject, mover, calibre, _) = DualFormatSubject("/audiobooks/Author/Title/Title.epub");
            var ebook = new BookFile { Id = 0, Path = "/downloads/Title.epub" };

            subject.UpgradeBookFile(ebook, DualFormatImport(ebook.Path));

            Assert.Multiple(() =>
            {
                Assert.That(mover.Moved, Is.True);
                Assert.That(calibre.Added, Is.Empty);
            });
        }

        [Test]
        public void replacing_a_plain_file_left_in_the_calibre_library_does_not_ask_calibre_about_it()
        {
            var (subject, _, calibre, _) = DualFormatSubject("/books/Author/Title/Author - Title.epub");
            var loose = new BookFile { Id = 5, CalibreId = 0, Path = "/books/Author/Title/Author - Title.epub" };
            var ebook = new BookFile { Id = 0, Path = "/downloads/Title.epub" };

            Assert.DoesNotThrow(() => subject.UpgradeBookFile(ebook, DualFormatImport(ebook.Path, loose), copyOnly: true));

            Assert.Multiple(() =>
            {
                Assert.That(calibre.Other, Is.Empty);
                Assert.That(calibre.Added, Is.EqualTo(new[] { ebook }));
            });
        }
    }
}
