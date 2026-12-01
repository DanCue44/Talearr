import _ from 'lodash';
import PropTypes from 'prop-types';
import React, { Component } from 'react';
import Icon from 'Components/Icon';
import IconButton from 'Components/Link/IconButton';
import Link from 'Components/Link/Link';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import MonitorToggleButton from 'Components/MonitorToggleButton';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import { icons, kinds, sortDirections } from 'Helpers/Props';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import translate from 'Utilities/String/translate';
import getToggledRange from 'Utilities/Table/getToggledRange';
import BookRowConnector from './BookRowConnector';
import tableStyles from './AuthorDetailsBookTable.css';
import styles from './AuthorDetailsSeries.css';

class AuthorDetailsSeries extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      isOrganizeModalOpen: false,
      isManageBooksOpen: false,
      isRemoveSeriesOpen: false,
      isRemovingSeries: false,
      removeSeriesError: null,
      lastToggledBook: null
    };
  }

  componentDidMount() {
    this._expandByDefault();
  }

  componentDidUpdate(prevProps) {
    const {
      authorId
    } = this.props;

    if (prevProps.authorId !== authorId) {
      this._expandByDefault();
      return;
    }
  }

  //
  // Control

  _expandByDefault() {
    const {
      id,
      onExpandPress
    } = this.props;

    onExpandPress(id, true);
  }

  isSeriesMonitored(series) {
    const { selectedMediaType } = this.props;

    // Use media-type specific monitoring field
    if (selectedMediaType === 'audiobook') {
      return series.items.every((book) => book.audiobookMonitored);
    } else if (selectedMediaType === 'ebook') {
      return series.items.every((book) => book.ebookMonitored);
    }

    // Fallback: check if any media type is monitored
    return series.items.every((book) => book.audiobookMonitored || book.ebookMonitored);
  }

  isSeriesSaving(series) {
    return series.items.some((book) => book.isSaving);
  }

  //
  // Listeners

  onExpandPress = () => {
    const {
      id,
      isExpanded
    } = this.props;

    this.props.onExpandPress(id, !isExpanded);
  };

  onMonitorBookPress = (bookId, monitored, { shiftKey }) => {
    const lastToggled = this.state.lastToggledBook;
    const bookIds = [bookId];

    if (shiftKey && lastToggled) {
      const { lower, upper } = getToggledRange(this.props.items, bookId, lastToggled);
      const items = this.props.items;

      for (let i = lower; i < upper; i++) {
        bookIds.push(items[i].id);
      }
    }

    this.setState({ lastToggledBook: bookId });

    this.props.onMonitorBookPress(_.uniq(bookIds), monitored);
  };

  onMonitorSeriesPress = (monitored, { shiftKey }) => {
    const bookIds = this.props.items.map((book) => book.id);

    this.props.onMonitorBookPress(_.uniq(bookIds), monitored);
  };

  //
  // Render

  // Talearr #14: Remove series.
  onRemoveSeriesPress = () => {
    this.setState({ isRemoveSeriesOpen: true, removeSeriesError: null });
  };

  onRemoveSeriesCancel = () => {
    this.setState({ isRemoveSeriesOpen: false, removeSeriesError: null });
  };

  onRemoveSeriesConfirm = () => {
    const { id, authorId, onSeriesRemoved } = this.props;

    this.setState({ isRemovingSeries: true, removeSeriesError: null });

    const { request } = createAjaxRequest({
      url: '/talearr/removedseries',
      method: 'POST',
      dataType: 'json',
      contentType: 'application/json',
      data: JSON.stringify({ seriesId: id, authorId })
    });

    request.done(() => {
      this.setState({ isRemovingSeries: false, isRemoveSeriesOpen: false });
      onSeriesRemoved();
    });

    request.fail((xhr) => {
      const message = (xhr.responseJSON && xhr.responseJSON.message) || 'Could not remove this series.';
      this.setState({ isRemovingSeries: false, removeSeriesError: message });
    });
  };

  render() {
    const {
      label,
      items,
      positionMap,
      columns,
      isExpanded,
      sortKey,
      sortDirection,
      onSortPress,
      isSmallScreen,
      onTableOptionChange,
      selectedMediaType
    } = this.props;
    const tableColumns = columns.map((column) => ({
      ...column,
      className: column.className || tableStyles[column.name]
    }));

    return (
      <div
        className={styles.bookType}
      >
        <div className={styles.seriesTitle}>
          <MonitorToggleButton
            size={24}
            monitored={this.isSeriesMonitored(this.props)}
            isSaving={this.isSeriesSaving(this.props)}
            onPress={this.onMonitorSeriesPress}
          />

          <Link
            className={styles.expandButton}
            onPress={this.onExpandPress}
          >
            <div className={styles.header}>
              <div className={styles.left}>
                {
                  <div>
                    <span className={styles.bookTypeLabel}>
                      {label}
                    </span>

                    <span className={styles.bookCount}>
                      {translate('AuthorDetailsSeriesBooksCount', { count: items.length })}
                    </span>
                  </div>
                }

              </div>

              <Icon
                className={styles.expandButtonIcon}
                name={isExpanded ? icons.COLLAPSE : icons.EXPAND}
                title={isExpanded ? translate('IsExpandedHideBooks') : translate('IsExpandedShowBooks')}
                size={24}
              />

              {
                !isSmallScreen &&
                  <span>&nbsp;</span>
              }

            </div>
          </Link>

          {/* Talearr: series page with series monitoring (docs/TALEARR_SERIES.md) */}
          <IconButton
            className={styles.talearrSeriesLink}
            name={icons.OVERVIEW}
            size={18}
            title="Series page: monitor this series"
            to={`/talearr/series/${this.props.id}`}
          />

          {
            !this.props.narrator &&
              <IconButton
                className={styles.talearrSeriesLink}
                name={icons.REMOVE}
                size={18}
                title="Remove series: take these books out of this series"
                onPress={this.onRemoveSeriesPress}
              />
          }
        </div>

        <ConfirmModal
          isOpen={this.state.isRemoveSeriesOpen}
          kind={kinds.DANGER}
          title="Remove Series"
          message={
            <div>
              <div>
                {`Take every book out of "${label}"? The books stay in the library and in their other series. Refreshing the author will not add this series back. You can restore it at the bottom of this page.`}
              </div>
              {
                this.state.removeSeriesError &&
                  <div className={styles.removeSeriesError}>{this.state.removeSeriesError}</div>
              }
            </div>
          }
          confirmLabel="Remove"
          isSpinning={this.state.isRemovingSeries}
          onConfirm={this.onRemoveSeriesConfirm}
          onCancel={this.onRemoveSeriesCancel}
        />

        <div>
          {
            isExpanded &&
              <div className={styles.books}>
                <Table
                  className={tableStyles.table}
                  columns={tableColumns}
                  sortKey={sortKey}
                  sortDirection={sortDirection}
                  onSortPress={onSortPress}
                  onTableOptionChange={onTableOptionChange}
                >
                  <TableBody>
                    {
                      items.map((item) => {
                        return (
                          <BookRowConnector
                            key={item.id}
                            columns={columns}
                            {...item}
                            selectedMediaType={selectedMediaType}
                            position={positionMap[item.id]}
                            onMonitorBookPress={this.onMonitorBookPress}
                          />
                        );
                      })
                    }
                  </TableBody>
                </Table>

                <div className={styles.collapseButtonContainer}>
                  <IconButton
                    iconClassName={styles.collapseButtonIcon}
                    name={icons.COLLAPSE}
                    size={20}
                    title={translate('HideBooks')}
                    onPress={this.onExpandPress}
                  />
                </div>
              </div>
          }
        </div>
      </div>
    );
  }
}

AuthorDetailsSeries.propTypes = {
  id: PropTypes.number.isRequired,
  authorId: PropTypes.number.isRequired,
  label: PropTypes.string.isRequired,
  sortKey: PropTypes.string,
  sortDirection: PropTypes.oneOf(sortDirections.all),
  items: PropTypes.arrayOf(PropTypes.object).isRequired,
  positionMap: PropTypes.object.isRequired,
  columns: PropTypes.arrayOf(PropTypes.object).isRequired,
  isExpanded: PropTypes.bool,
  isSmallScreen: PropTypes.bool.isRequired,
  onTableOptionChange: PropTypes.func.isRequired,
  onExpandPress: PropTypes.func.isRequired,
  onSortPress: PropTypes.func.isRequired,
  onMonitorBookPress: PropTypes.func.isRequired,
  onSeriesRemoved: PropTypes.func.isRequired,
  narrator: PropTypes.string,
  uiSettings: PropTypes.object.isRequired,
  selectedMediaType: PropTypes.string
};

export default AuthorDetailsSeries;
