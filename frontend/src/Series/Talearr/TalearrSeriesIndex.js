import React, { Component } from 'react';
import Alert from 'Components/Alert';
import CheckInput from 'Components/Form/CheckInput';
import Label from 'Components/Label';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageJumpBar from 'Components/Page/PageJumpBar';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import { icons, kinds, sortDirections } from 'Helpers/Props';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import { describeRule, readError } from './seriesFormat';
import styles from './TalearrSeriesIndex.css';

const columns = [
  { name: 'title', label: 'Series', isSortable: true, isVisible: true },
  { name: 'authors', label: 'Author', isSortable: true, isVisible: true },
  { name: 'books', label: 'Books', isSortable: true, isVisible: true },
  { name: 'audiobooks', label: 'Audiobooks', isSortable: true, isVisible: true },
  { name: 'ebooks', label: 'Ebooks', isSortable: true, isVisible: true },
  { name: 'monitoring', label: 'Monitoring', isSortable: true, isVisible: true }
];

const storageKey = 'talearr.series.monitoredOnly';
const sortStorageKey = 'talearr.series.sort';

function readMonitoredOnly() {
  try {
    return window.localStorage.getItem(storageKey) === 'true';
  } catch (e) {
    return false;
  }
}

function readSort() {
  try {
    const stored = JSON.parse(window.localStorage.getItem(sortStorageKey));

    if (stored && columns.some((c) => c.name === stored.sortKey) && sortDirections.all.includes(stored.sortDirection)) {
      return stored;
    }
  } catch (e) {
    // Falls back to the default below.
  }

  return { sortKey: 'title', sortDirection: sortDirections.ASCENDING };
}

// "The Devils" is filed under D.
function sortTitle(series) {
  return (series.title || '').toLowerCase().replace(/^(the|an|a)\s+/, '').trim();
}

function jumpCharacter(series) {
  const char = sortTitle(series).charAt(0);

  return (/\p{L}/u).test(char) ? char : '#';
}

const sortValues = {
  title: sortTitle,
  authors: (series) => series.authors.join(', ').toLowerCase(),
  books: (series) => series.bookCount,
  audiobooks: (series) => series.audiobookFiles,
  ebooks: (series) => series.ebookFiles,
  monitoring: (series) => (series.rule ? 0 : 1)
};

function compare(a, b) {
  if (typeof a === 'number' && typeof b === 'number') {
    return a - b;
  }

  return String(a).localeCompare(String(b), undefined, { numeric: true });
}

// Ties are broken by title, so a column with many equal values still reads in order.
function sortSeries(items, sortKey, sortDirection) {
  const value = sortValues[sortKey] || sortTitle;
  const factor = sortDirection === sortDirections.DESCENDING ? -1 : 1;

  return items.slice().sort((a, b) => {
    return (factor * compare(value(a), value(b))) || compare(sortTitle(a), sortTitle(b));
  });
}

function rowId(series) {
  return `talearr-series-${series.seriesId}`;
}

// Talearr: every series in the library, with what Talearr monitors (docs/TALEARR_SERIES.md).
class TalearrSeriesIndex extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this._abortRequest = null;

    this.state = {
      isFetching: true,
      error: null,
      items: [],
      monitoredOnly: readMonitoredOnly(),
      ...readSort()
    };
  }

  componentDidMount() {
    this.fetchSeries();
  }

  componentWillUnmount() {
    if (this._abortRequest) {
      this._abortRequest();
      this._abortRequest = null;
    }
  }

  //
  // Data

  fetchSeries = () => {
    if (this._abortRequest) {
      this._abortRequest();
    }

    this.setState({ isFetching: true });

    const { request, abortRequest } = createAjaxRequest({
      url: '/talearr/series'
    });

    this._abortRequest = abortRequest;

    request.done((items) => {
      this.setState({ isFetching: false, error: null, items });
    });

    request.fail((xhr) => {
      if (!xhr.aborted) {
        this.setState({ isFetching: false, error: readError(xhr, 'Unable to load series.') });
      }
    });
  };

  //
  // Listeners

  onRefreshPress = () => {
    this.fetchSeries();
  };

  onMonitoredOnlyChange = ({ value }) => {
    try {
      window.localStorage.setItem(storageKey, value ? 'true' : 'false');
    } catch (e) {
      // Not remembered; the toggle still works.
    }

    this.setState({ monitoredOnly: value });
  };

  onSortPress = (sortKey) => {
    this.setState((state) => {
      const sortDirection = state.sortKey === sortKey && state.sortDirection === sortDirections.ASCENDING ?
        sortDirections.DESCENDING :
        sortDirections.ASCENDING;

      try {
        window.localStorage.setItem(sortStorageKey, JSON.stringify({ sortKey, sortDirection }));
      } catch (e) {
        // Not remembered; the sort still works.
      }

      return { sortKey, sortDirection };
    });
  };

  onJumpBarItemPress = (character) => {
    const { items, monitoredOnly, sortKey, sortDirection } = this.state;
    const shown = sortSeries(monitoredOnly ? items.filter((s) => !!s.rule) : items, sortKey, sortDirection);
    const first = shown.find((series) => jumpCharacter(series) === character);
    const row = first ? document.getElementById(rowId(first)) : null;

    if (row) {
      row.scrollIntoView({ block: 'start' });
    }
  };

  //
  // Render

  render() {
    const { isFetching, error, items, monitoredOnly, sortKey, sortDirection } = this.state;
    const shown = sortSeries(monitoredOnly ? items.filter((s) => !!s.rule) : items, sortKey, sortDirection);

    // Letters to jump to, while the list is in title order.
    const characters = {};
    if (sortKey === 'title') {
      shown.forEach((series) => {
        const char = jumpCharacter(series);
        characters[char] = (characters[char] || 0) + 1;
      });
    }

    const order = Object.keys(characters).sort();
    if (sortDirection === sortDirections.DESCENDING) {
      order.reverse();
    }

    return (
      <PageContent title="Series">
        <PageToolbar>
          <PageToolbarSection>
            {/* Talearr: opened from the Books toolbar, so offer the way back. */}
            <PageToolbarButton
              label="Books"
              iconName={icons.BOOK}
              to="/books"
            />

            <PageToolbarButton
              label="Refresh"
              iconName={icons.REFRESH}
              isSpinning={isFetching}
              onPress={this.onRefreshPress}
            />
          </PageToolbarSection>
        </PageToolbar>

        <div className={styles.pageContentBodyWrapper}>
          <PageContentBody className={styles.contentBody}>
            <div className={styles.intro}>
              {'Monitor a series to have Talearr monitor and search every book in it, now and as new books appear, as audiobooks, ebooks or both.'}
            </div>

            <label className={styles.filter}>
              <CheckInput
                containerClassName={styles.check}
                name="monitoredOnly"
                value={monitoredOnly}
                onChange={this.onMonitoredOnlyChange}
              />
              {'Monitored series only'}
            </label>

            {
              isFetching && !items.length ?
                <LoadingIndicator /> :
                null
            }

            {
              error ?
                <Alert kind={kinds.DANGER}>{error}</Alert> :
                null
            }

            {
              !isFetching && !error && !shown.length ?
                <Alert kind={kinds.INFO}>
                  {monitoredOnly ? 'No series are monitored yet. Open a series to monitor it.' : 'No series are in the library yet.'}
                </Alert> :
                null
            }

            {
              shown.length ?
                <Table
                  columns={columns}
                  sortKey={sortKey}
                  sortDirection={sortDirection}
                  onSortPress={this.onSortPress}
                >
                  <TableBody>
                    {
                      shown.map((series) => {
                        return (
                          <TableRow
                            key={series.seriesKey}
                            id={rowId(series)}
                          >
                            <TableRowCell>
                              <Link to={`/talearr/series/${series.seriesId}`}>{series.title}</Link>
                            </TableRowCell>

                            <TableRowCell>{series.authors.join(', ')}</TableRowCell>
                            <TableRowCell>{series.bookCount}</TableRowCell>
                            <TableRowCell>{series.audiobookFiles} / {series.bookCount}</TableRowCell>
                            <TableRowCell>{series.ebookFiles} / {series.bookCount}</TableRowCell>

                            <TableRowCell>
                              <div className={styles.monitoring}>
                                <Label kind={series.rule ? kinds.PRIMARY : kinds.DISABLED}>
                                  {describeRule(series.rule)}
                                </Label>
                                {
                                  series.rule && series.rule.lastResult ?
                                    <span className={styles.lastResult}>{series.rule.lastResult}</span> :
                                    null
                                }
                              </div>
                            </TableRowCell>
                          </TableRow>
                        );
                      })
                    }
                  </TableBody>
                </Table> :
                null
            }
          </PageContentBody>

          {
            order.length ?
              <PageJumpBar
                items={{ characters, order }}
                onItemPress={this.onJumpBarItemPress}
              /> :
              null
          }
        </div>
      </PageContent>
    );
  }
}

export default TalearrSeriesIndex;
