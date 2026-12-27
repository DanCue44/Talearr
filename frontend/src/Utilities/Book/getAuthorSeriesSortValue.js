import { sortDirections } from 'Helpers/Props';

const noPosition = 999999;

// Talearr #37: the "Author, Series" order of the Books page, as one text to compare: the author,
// then their series by name with the books in reading order, then the books in no series. The
// server sorts the poster view the same way (TalearrAuthorSeriesSort).
export default function getAuthorSeriesSortValue(book, direction) {
  const author = (book.author?.sortNameLastFirst || book.authorTitle || '').toLowerCase();
  const [, name, position] = (/^(.*?)(?: #([^#]*))?$/).exec((book.seriesTitle || '').trim()) || [];
  const series = (name || '').toLowerCase();
  const number = position ? parseFloat(position) || 0 : noPosition;

  // Books in no series come last in both directions
  const comesSecond = direction === sortDirections.DESCENDING ? !!series : !series;

  return [
    author,
    comesSecond ? '1' : '0',
    series,
    number.toFixed(3).padStart(11, '0'),
    (book.title || '').toLowerCase()
  ].join('\u0001');
}
