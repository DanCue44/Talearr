# Changelog

Notable changes to Talearr are listed here, newest first. Talearr's version number is its own and is separate from the Chaptarr version it is based on.

## 0.18.99 - 2027-01-01

### Fixed
- A series on an author page no longer loses books when the metadata leaves some of them out, for example after an import. Every book is now listed under the series it names, and a library that already lost some gets them back at each author's next refresh (#42).
- The poster view of the Books page no longer stays on the spinner after switching quickly between All, Audiobooks and Ebooks (#42).

## 0.18.98 - 2026-12-28

### Fixed
- Authors and books found with an Audible search can be added when Audible gives no id for the author, as with Matt Fitton on Doctor Who - The 10th Doctor Adventures. Before, this failed with "Invalid provider ID format" (#41). Talearr now finds the author on Hardcover by name, so it needs a Hardcover token.

## 0.18.97 - 2026-12-27

### Changed
- Author sorts in the poster view of the Books page go by last name, like the other views.

### Fixed
- A book by two authors no longer shows as missing on the Series page, and is no longer searched for again, when its file is under the other author.
- Every sort of the Books page works in the poster view, and sorting by Monitored/Status works in every view.

## 0.18.96 - 2026-12-27

### Added
- An Author, Series sort for the Books page: each author's series by name with the books in reading order, then the books that are in no series (#37).

### Fixed
- After an update, a page that was still open now says so and offers to reload. Before, it kept running the old version until you refreshed it yourself. This works for updates after this one (#38, #40).
- Sorting the Books posters by Author, Title works with every filter. With some, such as Monitored or Missing, the list failed to load.
- With an author sort, the letters on the right of the Books page jump to the right author in the Overview and Table views.
- New look, light theme: the text in the View, Sort and Filter menus is readable.

## 0.18.95 - 2026-12-26

### Fixed
- The Series page no longer lists a novel twice when Hardcover has a second copy of it next to one marked as a collection, such as The End of All Things (#40).
- A novel that first came out in parts, such as The Human Division, is a normal book of its series and no longer skipped as a box set. Books you already have no longer show a note about being skipped (#40).
- M4A and other audio files are labeled with their own type instead of MP3 (#38).

## 0.18.94 - 2026-12-25

### Added
- Sort the Series page by any column: click a heading, and click it again to reverse the order. In title order a bar of letters on the right jumps to a letter, as on the Authors page (#35).

### Fixed
- A series is no longer listed twice on the Series page, once for its audiobooks and once for its ebooks. This happened when the two sides carried different ids. Monitoring such a series now covers both formats (#35).
- The audiobook and ebook counts on the Series page count the same books as the Books column.

## 0.18.93 - 2026-12-22

### Added
- A File Type entry in the Books custom filter (Filter > Custom Filters), to list books by the type of their files, for example audiobooks that are still MP3 (#36).

## 0.18.92 - 2026-12-22

### Added
- Change Cover on the book page. Pick a cover from the book's other editions, Audible, Apple Books or Open Library, upload an image from your computer, or paste a link to one. The chosen cover stays through refreshes, and where Talearr writes a cover file into the book's folder, that file is updated too (#34).
- Series has its own entry in the Library menu, next to Authors and Books (#35).
- An optional new look for the whole app: Settings > UI > Look. Classic stays the default, so nothing changes unless you pick New. Saving reloads the page, and you can switch back the same way.

### Changed
- The selected format in the Ebook / Audiobook switch is now shown in the Talearr orange.
- A toolbar button that cannot be used right now is shown in the toolbar's own color, dimmed, instead of grey.

## 0.18.91 - 2026-12-21

### Fixed
- A book by two authors who are both in the library no longer shows as missing under the author whose listing does not hold the file. That listing now says "In library" and names the author the file is under, counts as available for the author, and leaves Wanted and the missing searches, so the book is not downloaded a second time. Nothing has to be imported again (#33).

## 0.18.90 - 2026-12-21

### Fixed
- A multi-file audiobook no longer gets a folder for every file when the naming format has the part number in the folder name. The part number is now only used in the file name, so all files of a book stay in one folder (#32).

## 0.18.89 - 2026-12-18

### Fixed
- A book whose monitored edition has no cover now shows the same cover in the Library as on its book page, taken from another edition of the book, instead of the placeholder. The monitored edition does not change (#31).

## 0.18.88 - 2026-12-16

### Fixed
- When a book you request has no edition the metadata profile accepts (for example its only edition lists no language and the profile does not allow unknown languages), Add Book now says which profile turned it down and why, instead of saying the book is still being prepared. The request is no longer retried every few minutes; change the profile and add the book again. A request already waiting this way stops with the same reason on its next attempt (#30).

## 0.18.87 - 2026-12-16

### Fixed
- An author in your library is no longer renamed to a second, broken Hardcover entry for the same person (such as "Nathan Hystad, Nathan Hystad"). This happened when a request or the metadata server pointed at that entry. An author already renamed this way moves back to its proper entry and name on the next author refresh, with its books, files and monitoring. There is no need to delete and re-add the author (#29).
- A series that Hardcover lists more than once for an author under the same name now shows as one series, so a box set sits with the rest of its series (#29). To keep them separate, turn off the new Join Same Name Series option in Settings > Metadata. A one-time notice on System > Status points to it and goes away once that page is opened.
- An audiobook added from an Audible search is no longer dropped on a later refresh because its title holds one of the metadata profile's ignored terms (#29).

## 0.18.86 - 2026-12-15

### Fixed
- Requesting a book whose title holds one of the metadata profile's ignored terms (such as "Boxed Set") no longer gets stuck at "being prepared by the metadata server". The book was added and then removed again right away, and the request retried every few minutes. A requested book now keeps its editions whatever the ignored terms say, and a request already stuck this way finishes by itself after the update (#29).

## 0.18.85 - 2026-12-15

### Fixed
- Hardcover now lists some audiobooks a second time with the series place in the title ("On the Shoulders of Titans: Arcane Ascension, Book 2") or titled like a duplicate of the book. Those listings were added as extra books, and the book's file moved onto the extra one, leaving the book itself Missing. They are now part of the book, and the next author refresh merges extra books already added back into the book, files included (#17).

## 0.18.84 - 2026-12-11

### Fixed
- An Audible audiobook that holds several books, named in its subtitle ("The Dead Man Volume 1: Face of Evil, Ring of Knives, Hell in Heaven"), is its own book again. It was attached to the first book it holds and showed under that book's title. If files were already linked to it, the next author refresh moves them, and the monitoring, to the volume. Nothing on disk changes. (#28)

## 0.18.83 - 2026-12-11

### Fixed
- Adding a book by an author already in your library no longer fails with "Selected root folder ... is not configured" when the last root folder you used in an add window has since been removed. The author's own root folder is used. (#27)

## 0.18.82 - 2026-12-10

### Fixed
- Adding a book by an author already in your library now shows the author's own root folder. It used to show the last root folder used in any add window, labeled "Using existing author folder", although the book was saved to the author's folder. When the author has no root folder yet for that media type, the window lets you pick one. (#27)

## 0.18.81 - 2026-12-09

### Added
- Reader Folder connection in Settings > Connect: copies each ebook imported from a download to a folder a reader app watches, such as the Calibre-Web Automated ingest folder. Choose the ebook formats (EPUB by default), an author subfolder and KEPUB conversion per folder, and add as many folders as you need. Each file is sent once per folder, even after the reader removes its copy. (#11, #23, thanks @TuSKan)

### Changed
- The Reader hand-off setting in Settings > Conversion moved to a Reader Folder connection on update, with the same folder and options, so books it already sent are not sent again. Failed copies and the retry button stay in Settings > Conversion under Reader folder deliveries.

### Fixed
- Edit Book no longer crashes when opened from a library poster before the book's own page was visited. (#24, thanks @TuSKan)

## 0.18.80 - 2026-12-09

### Added
- Settings > Metadata has a Daily request reserve for Hardcover (default 200): the number of Hardcover requests kept back each day for searches and lists. Set it to 0 to use the full daily limit. (#25, thanks @TuSKan)

### Fixed
- Once Hardcover's daily request limit resets (midnight UTC), Talearr reads author and book data again without a restart. Pending requests wait for the reset instead of retrying against the limit. (#25, thanks @TuSKan)
- A book requested from Allseerr while Hardcover's daily reserve is reached is queued and added later, instead of the request failing. (Allseerr #16)
- A pending request that stays unavailable now retries every 5 minutes for the first hour, then every 30 minutes, then every 6 hours, instead of every 5 minutes forever. Each retry reads the author's whole catalog, so a few stuck requests could use up a day of Hardcover requests.

## 0.18.79 - 2026-12-09

### Fixed
- A book requested from Allseerr that Hardcover does not list is now added from the Goodreads data instead of waiting forever. (Allseerr #16)
- Ebooks for an author who also has audiobooks are imported through Calibre again, instead of being copied into the Calibre folder as plain files. (#19)
- A download that import matched to another book by the same author (book 1 of the series, the book named after the series, an omnibus) is imported into the grabbed book when its ASIN, series number, title tag or running time say it is that book. A release whose title names the wanted book is no longer blocklisted after such a mismatch, and automatic searches no longer grab a release that names another number of the wanted book's series. (#20)
- An audiobook whose book still carries the print or ebook release date now counts as released on its audiobook edition's date: it shows on the calendar and in the iCal feed on that date, and it stays off Wanted Missing and out of searches until then. The book's own date is unchanged. (#21)
- A release that writes "Book 16" for a title ending in a number, like "The Primal Hunter Book 16 - Zogarth" for "The Primal Hunter 16", is no longer rejected as a Title/Author mismatch. Releases naming another number of the series are still rejected. (#22)

## 0.18.78 - 2026-12-08

### Fixed
- An audiobook added while only Audible listed it is no longer added a second time once Hardcover starts listing the book. The copy you have is updated in place and keeps its files and monitoring, so the book is not searched and downloaded again. Copies already doubled by earlier versions are not removed. (#17)

## 0.18.77 - 2026-12-01

### Added
- Remove series: each series on an author page has a remove button that takes every book out of that series (audiobook and ebook) in one step. The books stay in the library and in their other series, and refreshing the author does not add the series back. Removed series are listed under the author's series with a Restore button. (#14)

### Fixed
- A series listed under two names, like "Uplink Squadron" and "Uplink Squadron Series", now shows once. The two are joined only when the names match apart from a trailing "Series", each is the only one with that name, and they share at least one book. A leftover copy from older metadata is removed the next time the author is refreshed. (#14)

## 0.18.76 - 2026-11-30

### Fixed
- An audiobook series you own in only one narration no longer splits off into a separate "Series (Narrated by ...)" group that takes the books out of the series. Groups like that are folded back into the series the next time the author is refreshed. (#15)
- Changing a book's series in Edit book details now also removes it from a "(Narrated by ...)" group, so it no longer shows in both. (#15)

## 0.18.75 - 2026-11-28

### Fixed
- A Publisher's Pack added from an Audible search result is now found under its Audible id, so the add finishes, Link Existing Files links the files, and the pack shows in the author's list right away instead of being queued. (#13)
- Manual Import uses a pack or book already in your library when it has no file yet, instead of offering to add it again and then refusing the file. (#13)
- Audiobookshelf items whose subtitle is the word "null" no longer show it in titles.

### Changed
- Manual Import and Link Existing Files problems now say which files were not imported and why, and stay on screen until you click them. (#13)

## 0.18.74 - 2026-11-27

### Changed
- Link Existing Files in the Add Book window now also lists audiobook files Talearr already has on another book or as unmapped files (for example a Publisher's Pack attached to book 1), labeled with where they are now. Ticking one moves those files to the new book without touching anything on disk. (#13)

## 0.18.73 - 2026-11-27

### Fixed
- Audiobook Only now hides books that only have Kindle or print editions. Talearr stores Kindle ASINs in the same field as Audible ones, and those were counted as audiobook editions. (#12)

## 0.18.72 - 2026-11-27

### Added
- Audiobook Only (Settings > Metadata, off by default): ebooks, and audiobooks of books that have no audiobook edition yet, are hidden from the author, series and book lists, the calendar and Wanted, are not counted as missing and are not searched or grabbed automatically. Nothing is deleted, and a book shows up again as soon as a metadata refresh finds an audiobook edition. (#12)
- Link Existing Files in the Add Book window: when Audiobookshelf or the author's folder already has a matching audiobook, you can link it while adding the book instead of searching. It is imported like Manual Import. (#13)

### Fixed
- Audiobook packs that hold several books (such as Audible's Publisher's Pack) are no longer imported as copies of book 1: they go to the matching pack entry or wait in Manual Import, and an author refresh fixes packs already attached to the wrong book. (#14)
- The Clean Series From Titles checkbox now saves. (#3)

## 0.18.71 - 2026-11-24

### Added
- Clean Series From Titles (Settings > Metadata, off by default): books are shown and named without the series in the title, so "Viridian Gate Online: The Lich Priest: The Viridian Gate Archives, Book 5" becomes "The Lich Priest". Searches try the full metadata title first, then the shorter one, and releases named either way are recognized. Run Rename Files after turning it on. (#3)
- Display Title in the Edit book dialog: set your own title for a book, used for what Talearr shows and for file and folder names. Edit Details still changes the title everywhere. (#3)
- Make Primary on each additional audiobook recording, so you can choose which recording is the primary one and remove the old one. (#3)

### Fixed
- A book no longer lists the same audiobook recording twice with the primary one Missing: imports go to the book itself, and existing duplicates are merged on their own. (#3)
- Book requests that name a book by its Goodreads id (as Allseerr sends) now find the author's Hardcover book of the same title instead of waiting in the pending queue forever. A request that still cannot be matched stops after about two hours and shows why.

## 0.18.70 - 2026-11-22

### Fixed
- A download whose author name has a one-letter slip (an ebook of One Second After credited to "William R. Fortschen") is no longer rejected as another author's book. Only one word of the name may differ, by one letter or two swapped neighbours, in a word of seven letters or more.

## 0.18.69 - 2026-11-22

### Added
- Search on release day (Settings > Indexers, off by default): a monitored book is searched once when it comes out, and the scheduled missing search tries new releases first.
- Preferred Series in the Edit book dialog: for a book in more than one series, pick the one used for the series naming tokens and for sorting. Kept through refreshes.
- Lock Edition in the Edit book dialog: metadata refreshes, import lists and automatic switching never change the edition you picked.
- New wishlist sources: an owned Audible library export (added without searching), a pasted or uploaded list of author names, and a list of author names, ISBNs or ASINs read from a URL.
- A {Book Language} naming token.
- Import list exclusions can be searched and show when each one was added.
- The Add New page lists author adds and refreshes that are waiting or running, with a cancel button for waiting ones.

### Changed
- MAM searches that find nothing also try the title without apostrophes ("Enders Game") and the author name without middle initials or accents.

### Fixed
- The comics search no longer lists novel series that share a name with the search, such as the John Matherson books (One Second After) shown as a comic.

## 0.18.68 - 2026-11-20

### Fixed
- Audiobooks that Audible titles after their series (every Illusionist book is listed as "Viridian Gate Online", some without their own title) are now matched to the right book by series and book number, and keep the book's own title (#3).
- An Audible audiobook no longer goes to a bare Hardcover copy of a book that sits outside any series when the real book is in the series. The profile filters dropped such copies, and the audiobook with them.

## 0.18.67 - 2026-11-17

### Added
- A new grab policy, Prefer Abridged: abridged releases rank first and unabridged ones are still accepted. It can be set globally or per book.

### Fixed
- Asking for a second recording of an audiobook (such as the abridged reading while the unabridged one is still being searched for) adds it as a recording of its own instead of switching the book to it, so the reading already wanted keeps being searched for.
- When a completed download matches a different edition than the one grabbed for, the message now says how the two differ (abridged or unabridged, narrator, publisher, year, ISBN or ASIN) and how long the files run. A download that turns out to be the other reading is failed and replaced when failing rejected imports is on.
- While looking for an abridged recording, a release with no abridged or unabridged marking that is as large as the unabridged reading would be is skipped.

## 0.18.66 - 2026-11-17

### Fixed
- When Audible leads an author's audiobook details, books that only Audible lists are no longer dropped by the metadata profile's popularity rule. They now carry Audible's listener ratings, and owned copies are protected (#10).
- An author that Hardcover lists twice keeps its own name and details when a library scan finds it through the other Hardcover entry (#10).

## 0.18.65 - 2026-11-17

### Fixed
- Audible-only audiobooks that carry the author's Audible id now add to the matching library author instead of failing with "not found" (#10).

## 0.18.64 - 2026-11-16

### Fixed
- Audible results for authors listed without a middle name, or without an Audible author id, are now matched to the right library author and can be added (#10).
- An author's Audible catalog falls back to a first and last name search when the full name finds nothing.

## 0.18.63 - 2026-11-16

### Changed
- The root folder edit dialog also offers to apply Monitor New Books to the authors in the folder whose setting does not match, even when the folder's value itself is unchanged (#8).

## 0.18.62 - 2026-11-14

### Added
- When a root folder's Monitor New Books setting changes, the edit dialog offers to apply the new value to the authors already in that folder (#8).

### Fixed
- Manual import can relink a file that is already tracked under a different book to the book you pick, without copying, moving or renaming it. This also works in read-only library folders (#9).

## 0.18.61 - 2026-11-10

### Added
- The add search also asks Audible and lists audiobooks that Hardcover does not have for an author in the library. Added books stay with the author on later refreshes.
- New grab policy setting "Fail stalled downloads" (on by default): a download left paused in NZBGet for 6 hours with no progress is failed, blocklisted and searched again.

### Changed
- The delete dialogs no longer tick "Don't add this audiobook back" by default.

## 0.18.60 - 2026-11-09

### Added
- Audible fills gaps in Hardcover's audiobook data (on by default): missing audiobook editions, series, series numbers and ASINs. Hardcover's own values are never replaced.
- Per author, Audible can lead audiobook details, so its editions, series and numbers win and audiobooks Hardcover does not list are added.

### Fixed
- Series from the Talearr (Hardcover) metadata source are now saved instead of being dropped.

## 0.18.59 - 2026-11-09

### Fixed
- Old copies of a book carried over under different ids are merged into the copy that holds the files on refresh.
- A series label after a title (such as "book 2" in a subtitle) is no longer read as a different book.

## 0.18.58 - 2026-11-09

### Fixed
- Unmonitoring a book from its Edit dialog now sticks.
- An old book row that holds the files is merged with the server's empty copy of the same book on refresh, so the book no longer shows twice.

## 0.18.57 - 2026-11-08

### Fixed
- Edit Details links a book whose series name is left over from older metadata to that series when saved.
- Author refresh no longer fails for authors without a biography.
- Merging authors shows the kept author right away instead of a blank page until reload.
- A book whose old provider id the server no longer returns is updated in place instead of getting a second row.
- With the Hardcover source, duplicate works whose subtitle only names the series are folded together, and adding a book found by a Goodreads search no longer brings back merged or extra books.

## 0.18.56 - 2026-11-07

### Added
- Edit Details on the book page: correct a book's title, series and number, and an audiobook's narrators. Edits survive metadata refreshes and can be reset to the provider's values (#3).
- Merge Author on the author page, and the Duplicates page also suggests authors whose names differ only by a middle name or initial (#3).
- Optional read-only Calibre library lookup to identify ebooks in Retry Match and Manual Import (#4).

### Fixed
- A book moved by hand to another folder or root folder is no longer imported as a second recording.
- An unnumbered series slot takes the number from the book's own record.
- A reading sold under two ASINs shows once in the recordings list.

## 0.18.55 - 2026-11-06

### Fixed
- Add another recording no longer offers the recording a book already has, and editions of the same recording show as one entry.

## 0.18.54 - 2026-11-05

### Fixed
- Organize & Rename renames a book inside whichever root folder holds it, instead of skipping it when the author is set to a different root folder.

## 0.18.53 - 2026-11-04

### Added
- A tip link in the Support Talearr box.

### Fixed
- Adding or editing a read-only root folder is undone with a clear error if its read-only protection cannot be saved.

## 0.18.52 - 2026-11-04

### Fixed
- Read-only root folders are saved and protected again. The setting was never read back, so those folders were not protected and a second save failed (#1).

## 0.18.51 - 2026-11-03

### Fixed
- EPUBs made by the Kindle conversion are added to the library instead of failing to save.

## 0.18.50 - 2026-11-03

### Added
- Convert to EPUB (Settings > Conversion): optionally turn AZW3 and KF8 MOBI ebooks into EPUB after import, plus a task to convert books already in the library. The Kindle file is kept by default.

### Changed
- New ebook quality profiles rank EPUB as the best format. Existing profiles keep their order.

## 0.18.49 - 2026-11-03

### Added
- Interactive search marks releases that were already grabbed for the book and asks before grabbing one again.

### Changed
- Book list pages build file statistics for their own books only, so large libraries page quickly on a busy server.
- A download client that refuses a release it already has now gets a plain error message.

## 0.18.48 - 2026-11-01

### Fixed
- A download whose grabbed edition was replaced by a metadata refresh now imports into the book's monitored edition instead of stopping with an error.

## 0.18.47 - 2026-10-31

### Changed
- Plex, Kavita, Subsonic, Discord and Join now see the Talearr name and icon. New download clients default to a "talearr" category, and the release group fallback in file names is "Talearr". Saved settings are not changed.
- Cover images and PDF metadata are handled by new libraries (SkiaSharp and PdfPig), which removes several security advisories. Covers are limited to JPEG, PNG, WebP, GIF and BMP.

### Fixed
- Custom scripts get the talearr_* and readarr_* copies of the environment variables as intended.

## 0.18.46 - 2026-10-27

### Fixed
- Comic imports that failed on Talearr's side recover: a release NZBGet turned down as a copy or duplicate imports from the earlier download, earlier failed imports are retried once at startup, and a release that imports after all comes off the blocklist.

## 0.18.45 - 2026-10-24

### Fixed
- Failed or unimportable comic releases are blocklisted and a new search starts right away.
- Comic releases wrapped in zip, rar or 7z archives are unpacked before import.

## 0.18.44 - 2026-10-24

### Added
- Comic previews include each volume's page count, description and Hardcover link.

## 0.18.43 - 2026-10-24

### Fixed
- The comics list says when Hardcover covers could not load, so request apps can ask again soon instead of keeping blank covers.

## 0.18.42 - 2026-10-23

### Added
- Request apps can ask for specific comic volumes: only those volumes are monitored and searched.

## 0.18.41 - 2026-10-23

### Fixed
- Comic covers prefer sharp Hardcover images over small store thumbnails.

## 0.18.40 - 2026-10-23

### Fixed
- The popular manga list is in the right order, trending skips series with almost no popularity, and the curated comics list makes fewer Hardcover calls.

## 0.18.39 - 2026-10-23

### Added
- Comics discover lists (trending, popular, releasing manga and a curated set of Western comics) and a series preview for request apps.

## 0.18.38 - 2026-10-23

### Fixed
- Hardcover comic series show covers in comic search.

## 0.18.37 - 2026-10-21

### Added
- Comics and manga search on the private tracker indexer, with the same account and ratio rules as book grabs.

### Fixed
- Browsers drop the cached old favicon.

## 0.18.36 - 2026-10-21

### Changed
- Comics moved into the main menu: Library > Comics, a Books / Comics and manga switch in Add New, Wanted > Comics and Settings > Comics. Old comics links redirect.

## 0.18.35 - 2026-10-21

### Fixed
- Kavita scans the whole library when a comic series folder is new, so the first volume shows up.
- ComicInfo.xml page counts match the pages actually written.

## 0.18.34 - 2026-10-21

### Added
- Comics and manga (phase 1): series and volumes from AniList and Hardcover, wanted list, indexer search and grab, import as CBZ with ComicInfo.xml, Kavita and Komga scans, age ratings with kids library limits, a MangaDex rating fallback and a comics category on download clients.

### Fixed
- The MQTT connection no longer stops the app from starting.

## 0.18.33 - 2026-10-21

### Added
- A "Why" tab on the book page explains how the book was matched, why a release was grabbed or skipped, and how imports went.
- Read-only library root folders: scanned and counted, but never moved, renamed, retagged, converted or deleted.
- {ISBN} and {ASIN} naming tokens.
- New connections: Emby / Jellyfin library rescan, MQTT with Home Assistant discovery, and Grimmory library rescan.
- Open Library and Bookwyrm import lists.
- OpenID Connect settings can be set from environment variables, including a secret file.
- The private tracker's abridged tag is read as an Abridged indexer flag.

### Changed
- The reader hand-off to Calibre-Web-Automated sends each library file once, never overwrites a different book, and lets failed copies be retried.

### Fixed
- Books no longer show blank covers behind placeholder editions.
- Selection counts in the All view count cards, not format rows.

## 0.18.32 - 2026-10-21

### Fixed
- Book page tabs reload when switching between eBook and Audiobook.
- Single-format cards on grouped pages show their quality profile again.

## 0.18.31 - 2026-10-21

### Added
- One book page per work, with an eBook / Audiobook switch.

### Changed
- The All formats book index groups works on the server and pages again.

### Fixed
- The Add series dialog no longer crashes on empty tags, and root folder tags apply.
- The root folder metadata profile picker sees new profiles and keeps the chosen one.
- Completed downloads whose files are not readable yet are retried for 24 hours before being blocked.
- m4a releases are graded the same at search and import.
- Author searches query each media type with its own categories.
- Saving a metadata profile with changed languages no longer hangs on large libraries.
- Adding an author's missing media type no longer stores every book twice.
- Security updates for a cryptography package and safer cover decoding.

## 0.18.30 - 2026-10-21

### Fixed
- Adding a series no longer crashes on empty tags.
- The light theme default label color is gray.

## 0.18.29 - 2026-10-21

### Fixed
- Combined book cards use the ebook cover.

## 0.18.28 - 2026-10-21

### Fixed
- Combined book cards list both formats' quality profiles.

## 0.18.27 - 2026-10-21

### Added
- In the All formats view on Books, a work's ebook and audiobook show as one card with a badge for each format.

## 0.18.26 - 2026-10-21

### Fixed
- Toolbar link buttons use the toolbar text color in the light theme.

## 0.18.25 - 2026-10-21

### Fixed
- The light theme toolbar is Talearr orange instead of the inherited maroon.

## 0.18.24 - 2026-10-21

### Added
- An All / eBooks / Audiobooks toggle on Books.

### Changed
- Library opens on Books, listed before Authors.
- The theme accent is Talearr orange.

## 0.18.23 - 2026-10-21

### Fixed
- Toolbar link buttons show their labels.
- Book titles shown from the edition drop format labels such as "(MP3 Book)".
- Merge All folds plain rows into a set's recording copy instead of skipping the set.

## 0.18.22 - 2026-10-20

### Fixed
- English books whose editions have no ISBN are no longer dropped as translations unless they have very few readers.

## 0.18.21 - 2026-10-20

### Added
- Merge All Books on the Duplicates page.

### Changed
- A shorter menu: Series and Find Duplicates move to the Books toolbar, Bookshelf to Authors, Ignored Downloads to Blocklist and Migrate to Backup. Old addresses keep working.
- Hardcover title variants of one work become one book, and format-only labels are removed from titles.
- Small polish on author pages, author cards and the Quickstart Hardcover button.

## 0.18.20 - 2026-10-20

### Changed
- Books without a cover show a dimmed Talearr logo with a readable title.
- The donations section is about Talearr and credits the Chaptarr team.
- More info links point to Talearr's reference and issues.

### Fixed
- The book grid no longer draws empty loading boxes after the last book.
- A working Hardcover source is no longer listed as a health issue.

## 0.18.19 - 2026-10-20

### Changed
- New installs start on the Talearr (Hardcover) metadata source; existing libraries stay on the metadata server until switched.
- Project files, issue templates and the Unraid template point at Talearr.

## 0.18.18 - 2026-10-20

### Fixed
- English-only profiles hide unknown-language editions whose titles are plainly not English.

## 0.18.17 - 2026-10-20

### Fixed
- Files tagged with only the main title of a subtitled edition now match.

## 0.18.16 - 2026-10-20

### Fixed
- Search queries drop subtitles after a spaced dash.
- Searches that find releases but grab none log the reasons.

## 0.18.15 - 2026-10-20

### Fixed
- An untitled Hardcover book no longer fails an author's whole refresh.

## 0.18.14 - 2026-10-20

### Added
- Talearr metadata source switch (off by default): add, refresh, lookups and import matching from Hardcover.

### Fixed
- The parts and sets rule no longer fails on editions without a title.

## 0.18.13 - 2026-10-20

### Changed
- Hardcover readers count toward the popularity rule, Open Library fills missing release years, and Hardcover series are kept.

## 0.18.12 - 2026-10-20

### Changed
- Help links open Talearr's GitHub issues.

### Fixed
- Hardcover API keys limited to catalog access are accepted.

## 0.18.11 - 2026-10-20

### Added
- The author page lists main works first, with collections, study guides, adaptations, repeat listings and other languages in a collapsed section.

## 0.18.10 - 2026-10-20

### Changed
- User-visible backend messages, help texts and logs say Talearr.

## 0.18.9 - 2026-10-20

### Added
- A Hardcover metadata source in shadow mode: it compares results with the metadata server without changing anything.

## 0.18.8 - 2026-10-20

### Added
- Tracked authors: requesting a single book adds the author in "only my books" mode, keeping only requested and owned books. Switch with "Only my books" / "Follow all books" on the author page.

### Fixed
- Explicitly requested books pass the metadata profile's book filters instead of staying pending.

## 0.18.7 - 2026-10-20

### Fixed
- Monitored books are protected by their per-format monitored flag.
- Pending request messages say Talearr.

## 0.18.6 - 2026-10-20

### Changed
- Monitored books are kept through metadata profile filters, and views default to the library.
- Fresh installs get light default filters (sets, omnibuses, study guides, unrated).

## 0.18.5 - 2026-10-20

### Changed
- Format toggles are ordered All, eBooks, Audiobooks.
- Authors without a photo show the plain Talearr logo behind their name.

## 0.18.4 - 2026-10-20

### Changed
- Authors without a photo show a muted Talearr icon.
- Links point at the renamed Talearr repository.

## 0.18.3 - 2026-10-19

### Changed
- The name is spelled Talearr everywhere it is shown.

## 0.18.2 - 2026-10-19

### Changed
- Every private tracker timing and aggressiveness value is a user setting, with suggested values in the help text.

## 0.18.1 - 2026-10-17

### Added
- Taste preferences for the private tracker freeleech filler: preferred and excluded categories and authors, and optional import of preferred picks while they keep seeding.

## 0.18.0 - 2026-10-17

### Added
- Private tracker ratio guard: grabs are blocked while the account is seed-only, and non-freeleech grabs must keep the ratio above a minimum.
- Optional freeleech seeding filler that fills free slots with freeleech torrents.
- Optional bonus points auto-spend for VIP, upload credit and wedges, with a reserve and daily limits.
- Power user progress on Activity > Seeding.

## 0.17.2 - 2026-10-17

### Added
- Activity > Seeding and a seeding API: what each torrent client is seeding, ratios, seed time and hit-and-run risk, with a health warning for at-risk private torrents.

## 0.17.1 - 2026-10-17

### Added
- Scheduled missing-books search (off by default): weekly or daily, a set number of books per run.

### Fixed
- Stricter release identity checks stop wrong grabs from bundles that only mention a short title, releases by another author, and releases that only name the series.

## 0.17.0 - 2026-10-17

### Added
- Migration from Readarr, Bookshelf and LazyLibrarian (System > Migrate), with a preview before applying.
- Ebook delivery: an OPDS catalog and Send to Kindle.
- Book tags, more custom filters and genre rules in metadata profiles.
- Manual import shows match confidence and language warnings and offers a Copy (no hardlinks) mode.
- Notifications: health restored, manual interaction required, failure payloads for webhooks, and richer Discord and Pushover messages.
- Optional Soulseek search and grab through slskd.
- Open Library fallback audiobooks are enriched from Audnexus.
- Private tracker freeleech wedge balance, with a warning when none are left.
- An Unraid template.

### Changed
- Torrent imports are always copied or hardlinked, never moved, so torrents keep seeding. A warning appears when hardlinks keep falling back to full copies.
- Merged duplicates stay merged across refreshes and adds.

### Fixed
- An upgrade that the recording guard rejects no longer loops; the book pauses upgrades for 7 days.
- qBittorrent works better with debrid proxies.

## 0.16.0 - 2026-10-17

### Added
- Bundles are grabbed only as a last resort, and only the wanted books from a bundle are imported. Interactive search marks bundles.
- Open Library fallback for search and add while the metadata server is down.
- A merge tool for duplicate authors and books (Library > Duplicates).
- Audio quality ladder, ebook format order and a Convert library to M4B task.
- Reader hand-off: copy imported ebooks to a watch folder such as Calibre-Web-Automated's, with optional KEPUB conversion.
- Private tracker session health checks, dynamic seedbox IP updates and freeleech ranking.

### Changed
- Faster library pages on large libraries.

## 0.15.3 - 2026-10-16

### Fixed
- The favicon loads without signing in.

## 0.15.2 - 2026-10-16

### Fixed
- Safari shows a proper tab icon.

## 0.15.1 - 2026-10-16

### Fixed
- metadata.json uses the book's clean title and tidy author and narrator names.
- cover.jpg uses the largest available cover and is never replaced by a smaller one.

## 0.15.0 - 2026-10-16

### Added
- Per-book abridged policy and an "abridged only" option.
- Audible facts are looked up right after a book is added.

## 0.14.1 - 2026-10-16

### Fixed
- A grab that fails with an indexer error (429, 5xx or timeout) is retried later instead of waiting for the next search.
- Adding a book for an existing author no longer stores each audiobook twice. An opt-in cleanup removes earlier duplicates.

## 0.14.0 - 2026-10-16

### Added
- Series monitoring: monitor a series as audiobooks, ebooks or both, including books that join it later.
- Wishlists from StoryGraph, Audible, Goodreads CSV exports and Hardcover lists.
- Format policy: prefer audiobook, audiobook only, ebook only or both, for the library and per author.

### Fixed
- Folders and files are named after the book title without format noise.

## 0.13.0 - 2026-10-16

### Added
- Audiobookshelf awareness: Talearr reads your Audiobookshelf library, shows an "In Audiobookshelf" badge, and can skip releases for books you already have there.

## 0.12.0 - 2026-10-16

### Added
- Audiobook recordings: track more than one recording of a book (abridged and unabridged, different narrators), with Audible facts per edition and a Recordings section on the book page.
- A recording-aware upgrade guard so a download only replaces files with a better copy of the same recording, with an option to keep both.
- Multi-disc and multi-file audiobooks import as one book in the right order.
- Audiobook naming tokens and an Audiobookshelf folder layout.
- Merge multi-file audiobooks into one chaptered M4B.

## 0.11.0 - 2026-10-16

### Added
- Grab policy settings: prefer unabridged audiobooks, opt-in bundles, fail imports that can never succeed, and cap automatic retries.
- Zip, rar and 7z downloads are unpacked before import, leaving the original download to keep seeding.
- Downloaded files in the wrong language are rejected.
- Interactive search shows a short, readable reason for each rejected release.
- A metadata server health probe; refreshes pause quietly while the server is down.

### Changed
- The app shows the Talearr name and new logo, including a dark sign-in page.
- Release titles match with or without a subtitle, article or series prefix, with guards against sequels and other books in a series.
- Edition choice prefers your language over popular translations.
- Audible-only duplicate books are folded into the matching book.
- Adding one book monitors only that book by default.
- The built-in updater is blocked inside Docker so it cannot install an upstream Chaptarr build.

### Fixed
- The monitored edition can be switched on books that had several monitored editions.

## 0.10.0 - 2026-10-15

### Added
- First Talearr version, starting from Chaptarr. Talearr gets its own version number, shown in System > Status with the Chaptarr version it is based on.
- A Talearr logo and name in the page title, login page and app manifest.
