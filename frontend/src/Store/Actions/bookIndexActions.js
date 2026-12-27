import { createAction } from 'redux-actions';
import { batchActions } from 'redux-batched-actions';
import { filterBuilderTypes, filterBuilderValueTypes, filterTypePredicates, sortDirections } from 'Helpers/Props';
import { createThunk, handleThunks } from 'Store/thunks';
import sortByName from 'Utilities/Array/sortByName';
import getAuthorSeriesSortValue from 'Utilities/Book/getAuthorSeriesSortValue';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import translate from 'Utilities/String/translate';
import { set, updateItem } from './baseActions';
import { filterPredicates, filters, getAuthorTagsForBook, sortPredicates } from './bookActions';
import createHandleActions from './Creators/createHandleActions';
import createSetClientSideCollectionFilterReducer from './Creators/Reducers/createSetClientSideCollectionFilterReducer';
import createSetClientSideCollectionSortReducer from './Creators/Reducers/createSetClientSideCollectionSortReducer';
import createSetTableOptionReducer from './Creators/Reducers/createSetTableOptionReducer';

//
// Variables

export const section = 'bookIndex';

// Talearr: the file types the File Type filter offers, audio first.
const talearrFileTypes = [
  'mp3', 'm4b', 'm4a', 'mp4', 'aac', 'flac', 'ogg', 'opus', 'wma', 'wav', 'mka',
  'epub', 'kepub', 'mobi', 'azw3', 'azw', 'pdf', 'cbz', 'cbr'
];

//
// State

export const defaultState = {
  isSaving: false,
  saveError: null,
  isDeleting: false,
  deleteError: null,
  sortKey: 'title',
  sortDirection: sortDirections.ASCENDING,
  secondarySortKey: 'title',
  selectedMediaType: 'all',
  secondarySortDirection: sortDirections.ASCENDING,
  view: 'posters',

  posterOptions: {
    detailedProgressBar: false,
    size: 'large',
    showTitle: true,
    showAuthor: true,
    showMonitored: true,
    showQualityProfile: true,
    showSearchAction: false
  },

  overviewOptions: {
    detailedProgressBar: false,
    size: 'medium',
    showReleaseDate: true,
    showMonitored: true,
    showQualityProfile: true,
    showAdded: false,
    showPath: false,
    showSizeOnDisk: false,
    showSearchAction: false
  },

  tableOptions: {
    showSearchAction: false
  },

  columns: [
    {
      name: 'select',
      columnLabel: () => translate('Select'),
      isSortable: false,
      isVisible: true,
      isModifiable: false,
      isHidden: true
    },
    {
      name: 'status',
      columnLabel: () => translate('Status'),
      isSortable: true,
      isVisible: true,
      isModifiable: false
    },
    {
      name: 'title',
      label: () => translate('Book'),
      isSortable: true,
      isVisible: true,
      isModifiable: false
    },
    {
      name: 'authorName',
      label: () => translate('Author'),
      isSortable: true,
      isVisible: true,
      isModifiable: true
    },
    {
      name: 'narrator',
      label: () => translate('Narrator'),
      isSortable: true,
      isVisible: true,
      isModifiable: true
    },
    {
      name: 'duration',
      label: () => translate('Duration'),
      isSortable: true,
      isVisible: false,
      isModifiable: true
    },
    {
      name: 'releaseDate',
      label: () => translate('ReleaseDate'),
      isSortable: true,
      isVisible: false
    },
    {
      name: 'qualityProfileId',
      label: () => translate('QualityProfile'),
      isSortable: true,
      isVisible: true
    },
    {
      name: 'added',
      label: () => translate('Added'),
      isSortable: true,
      isVisible: false
    },
    {
      name: 'bookFileCount',
      label: () => translate('BookFileCount'),
      isSortable: true,
      isVisible: true
    },
    {
      name: 'path',
      label: () => translate('Path'),
      isSortable: true,
      isVisible: false
    },
    {
      name: 'sizeOnDisk',
      label: () => translate('SizeOnDisk'),
      isSortable: true,
      isVisible: false
    },
    {
      name: 'genres',
      label: () => translate('Genres'),
      isSortable: false,
      isVisible: false
    },
    {
      name: 'ratings',
      label: () => translate('Rating'),
      isSortable: true,
      isVisible: false
    },
    {
      name: 'tags',
      label: () => translate('Tags'),
      isSortable: false,
      isVisible: false
    },
    {
      name: 'actions',
      columnLabel: () => translate('Actions'),
      isVisible: true,
      isModifiable: false
    }
  ],

  sortPredicates: {
    ...sortPredicates,

    // As the status column shows it; a book has no status field of its own
    status: function(item) {
      return item.audiobookMonitored || item.ebookMonitored ? 1 : 0;
    },

    authorName: function(item) {
      return item.author.sortName;
    },

    authorSeries: getAuthorSeriesSortValue,

    narrator: function(item) {
      return item.narrator || 'zzz'; // Put empty/null narrators at the end
    },

    duration: function(item) {
      return item.duration || '00:00:00'; // Put empty/null durations at the beginning
    },

    bookFileCount: function(item) {
      const { statistics = {} } = item;

      return statistics.bookFileCount || 0;
    },

    ratings: function(item) {
      const { ratings = {} } = item;

      return ratings.value;
    }
  },

  // Talearr: the Books page shows the library (monitored books) by default; the whole
  // catalog is one filter away
  selectedFilterKey: 'monitored',
  talearrLibraryFirst: 0,

  filters,

  filterPredicates: {
    ...filterPredicates,

    author: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];

      return predicate(item.author.authorName, filterValue);
    },

    narrator: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];

      return predicate(item.narrator || '', filterValue);
    },

    anyEditionOk: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];

      return predicate(item.anyEditionOk, filterValue);
    },

    // Talearr: book tags come from talearr.db, merged in by the collection selector.
    tags: function(item, filterValue, type, state) {
      const predicate = filterTypePredicates[type];
      const byBookId = (state && state.talearrBookTagsByBookId) || {};

      return predicate(byBookId[item.id] || [], filterValue);
    },

    // Talearr: the author's tags for this book's format.
    authorTags: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];

      return predicate(getAuthorTagsForBook(item), filterValue);
    },

    mediaType: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];

      return predicate([item.mediaType || 'audiobook'], filterValue);
    },

    hasFile: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];
      const bookFileCount = item.statistics ? item.statistics.bookFileCount : 0;

      return predicate(bookFileCount > 0, filterValue);
    },

    // Talearr: any narrator of any recording, also when the index hides the narrator.
    narrators: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];
      const names = [item.narrator, ...(item.availableNarrators || [])].filter(Boolean);

      return predicate(names.join(', '), filterValue);
    },

    // Talearr: the extensions of the book's files (mp3, m4b, epub ...), from its statistics.
    fileTypes: function(item, filterValue, type) {
      const predicate = filterTypePredicates[type];
      const fileTypes = (item.statistics && item.statistics.fileTypes) || [];

      return predicate(fileTypes, filterValue);
    }
  },

  filterBuilderProps: [
    {
      name: 'author',
      label: () => translate('Author'),
      type: filterBuilderTypes.STRING
    },
    {
      name: 'narrator',
      label: () => translate('Narrator'),
      type: filterBuilderTypes.STRING
    },
    {
      name: 'title',
      label: () => translate('Title'),
      type: filterBuilderTypes.STRING
    },
    {
      name: 'monitored',
      label: () => translate('Monitored'),
      type: filterBuilderTypes.EXACT,
      valueType: filterBuilderValueTypes.BOOL
    },
    {
      name: 'anyEditionOk',
      label: () => translate('AutomaticReleaseSwitching'),
      type: filterBuilderTypes.EXACT,
      valueType: filterBuilderValueTypes.BOOL
    },
    {
      name: 'qualityProfileId',
      label: () => translate('QualityProfile'),
      type: filterBuilderTypes.EXACT,
      valueType: filterBuilderValueTypes.QUALITY_PROFILE
    },
    {
      name: 'releaseDate',
      label: () => translate('ReleaseDate'),
      type: filterBuilderTypes.DATE,
      valueType: filterBuilderValueTypes.DATE
    },
    {
      name: 'added',
      label: () => translate('Added'),
      type: filterBuilderTypes.DATE,
      valueType: filterBuilderValueTypes.DATE
    },
    {
      name: 'bookFileCount',
      label: () => translate('BookFileCount'),
      type: filterBuilderTypes.NUMBER
    },
    {
      name: 'path',
      label: () => translate('Path'),
      type: filterBuilderTypes.STRING
    },
    {
      name: 'sizeOnDisk',
      label: () => translate('SizeOnDisk'),
      type: filterBuilderTypes.NUMBER,
      valueType: filterBuilderValueTypes.BYTES
    },
    {
      name: 'genres',
      label: () => translate('Genres'),
      type: filterBuilderTypes.ARRAY,
      optionsSelector: function(items) {
        const tagList = items.reduce((acc, Book) => {
          Book.genres.forEach((genre) => {
            acc.push({
              id: genre,
              name: genre
            });
          });

          return acc;
        }, []);

        return tagList.sort(sortByName);
      }
    },
    {
      name: 'ratings',
      label: () => translate('Rating'),
      type: filterBuilderTypes.NUMBER
    },
    {
      name: 'tags',
      label: () => 'Book Tags',
      type: filterBuilderTypes.ARRAY,
      valueType: filterBuilderValueTypes.TAG
    },
    {
      name: 'authorTags',
      label: () => 'Author Tags',
      type: filterBuilderTypes.ARRAY,
      valueType: filterBuilderValueTypes.TAG
    },
    {
      name: 'mediaType',
      label: () => 'Format',
      type: filterBuilderTypes.ARRAY,
      optionsSelector: function() {
        return [
          { id: 'audiobook', name: 'Audiobook' },
          { id: 'ebook', name: 'Ebook' }
        ];
      }
    },
    {
      name: 'hasFile',
      label: () => 'Has File',
      type: filterBuilderTypes.EXACT,
      valueType: filterBuilderValueTypes.BOOL
    },
    {
      name: 'narrators',
      label: () => 'Any Recording Narrator',
      type: filterBuilderTypes.STRING
    },
    {
      // Talearr: a fixed list, since the posters view does not hold every book to read them from.
      name: 'fileTypes',
      label: () => 'File Type',
      type: filterBuilderTypes.ARRAY,
      optionsSelector: function() {
        return talearrFileTypes.map((id) => ({ id, name: id.toUpperCase() }));
      }
    }
  ]
};

export const persistState = [
  'bookIndex.sortKey',
  'bookIndex.sortDirection',
  'bookIndex.selectedFilterKey',
  'bookIndex.selectedMediaType',
  'bookIndex.talearrLibraryFirst',
  'bookIndex.customFilters',
  'bookIndex.view',
  'bookIndex.columns',
  'bookIndex.posterOptions',
  'bookIndex.bannerOptions',
  'bookIndex.overviewOptions',
  'bookIndex.tableOptions'
];

//
// Actions Types

export const SET_BOOK_SORT = 'bookIndex/setBookSort';
export const SET_BOOK_FILTER = 'bookIndex/setBookFilter';
export const SET_BOOK_MEDIA_TYPE = 'bookIndex/setBookMediaType';
export const SET_BOOK_VIEW = 'bookIndex/setBookView';
export const SET_BOOK_TABLE_OPTION = 'bookIndex/setBookTableOption';
export const SET_BOOK_POSTER_OPTION = 'bookIndex/setBookPosterOption';
export const SET_BOOK_BANNER_OPTION = 'bookIndex/setBookBannerOption';
export const SET_BOOK_OVERVIEW_OPTION = 'bookIndex/setBookOverviewOption';
export const SAVE_BOOK_EDITOR = 'bookEditor/saveBookEditor';
export const BULK_DELETE_BOOK = 'bookEditor/bulkDeleteBook';

//
// Action Creators

export const setBookSort = createAction(SET_BOOK_SORT);
export const setBookFilter = createAction(SET_BOOK_FILTER);
export const setBookMediaType = createAction(SET_BOOK_MEDIA_TYPE);
export const setBookView = createAction(SET_BOOK_VIEW);
export const setBookTableOption = createAction(SET_BOOK_TABLE_OPTION);
export const setBookPosterOption = createAction(SET_BOOK_POSTER_OPTION);
export const setBookBannerOption = createAction(SET_BOOK_BANNER_OPTION);
export const setBookOverviewOption = createAction(SET_BOOK_OVERVIEW_OPTION);
export const saveBookEditor = createThunk(SAVE_BOOK_EDITOR);
export const bulkDeleteBook = createThunk(BULK_DELETE_BOOK);

//
// Action Handlers

export const actionHandlers = handleThunks({
  [SAVE_BOOK_EDITOR]: function(getState, payload, dispatch) {
    dispatch(set({
      section,
      isSaving: true
    }));

    const promise = createAjaxRequest({
      url: '/book/editor',
      method: 'PUT',
      data: JSON.stringify(payload),
      dataType: 'json'
    }).request;

    promise.done((data) => {
      dispatch(batchActions([
        ...data.map((book) => {
          return updateItem({
            id: book.id,
            section: 'books',
            ...book
          });
        }),

        set({
          section,
          isSaving: false,
          saveError: null
        })
      ]));
    });

    promise.fail((xhr) => {
      dispatch(set({
        section,
        isSaving: false,
        saveError: xhr
      }));
    });
  },

  [BULK_DELETE_BOOK]: function(getState, payload, dispatch) {
    dispatch(set({
      section,
      isDeleting: true
    }));

    const promise = createAjaxRequest({
      url: '/book/editor',
      method: 'DELETE',
      data: JSON.stringify(payload),
      dataType: 'json'
    }).request;

    promise.done(() => {
      // SignalR will take care of removing the book from the collection

      dispatch(set({
        section,
        isDeleting: false,
        deleteError: null
      }));
    });

    promise.fail((xhr) => {
      dispatch(set({
        section,
        isDeleting: false,
        deleteError: xhr
      }));
    });
  }
});

//
// Reducers

export const reducers = createHandleActions({

  [SET_BOOK_SORT]: createSetClientSideCollectionSortReducer(section),
  [SET_BOOK_FILTER]: createSetClientSideCollectionFilterReducer(section),

  [SET_BOOK_MEDIA_TYPE]: function(state, { payload }) {
    return Object.assign({}, state, { selectedMediaType: payload.mediaType });
  },

  [SET_BOOK_VIEW]: function(state, { payload }) {
    return Object.assign({}, state, { view: payload.view });
  },

  [SET_BOOK_TABLE_OPTION]: createSetTableOptionReducer(section),

  [SET_BOOK_POSTER_OPTION]: function(state, { payload }) {
    const posterOptions = state.posterOptions;

    return {
      ...state,
      posterOptions: {
        ...posterOptions,
        ...payload
      }
    };
  },

  [SET_BOOK_BANNER_OPTION]: function(state, { payload }) {
    const bannerOptions = state.bannerOptions;

    return {
      ...state,
      bannerOptions: {
        ...bannerOptions,
        ...payload
      }
    };
  },

  [SET_BOOK_OVERVIEW_OPTION]: function(state, { payload }) {
    const overviewOptions = state.overviewOptions;

    return {
      ...state,
      overviewOptions: {
        ...overviewOptions,
        ...payload
      }
    };
  }

}, defaultState, section);
