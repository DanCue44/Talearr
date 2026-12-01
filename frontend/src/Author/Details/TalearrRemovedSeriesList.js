import PropTypes from 'prop-types';
import React, { Component } from 'react';
import { connect } from 'react-redux';
import * as commandNames from 'Commands/commandNames';
import Button from 'Components/Link/Button';
import { kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import styles from './TalearrRemovedSeriesList.css';

// Talearr #14: series removed from this author page (Remove series on a series header). Restore
// takes the series off the list and refreshes the author, which adds it back.
class TalearrRemovedSeriesList extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      items: [],
      restoringId: null
    };
  }

  componentDidMount() {
    this.fetch();
    window.addEventListener('talearr-series-removed', this.onSeriesRemoved);
  }

  componentDidUpdate(prevProps) {
    if (prevProps.authorId !== this.props.authorId) {
      this.fetch();
    }
  }

  componentWillUnmount() {
    window.removeEventListener('talearr-series-removed', this.onSeriesRemoved);
  }

  //
  // Control

  fetch = () => {
    const { request } = createAjaxRequest({
      url: '/talearr/removedseries',
      data: { authorId: this.props.authorId }
    });

    request.done((items) => {
      this.setState({ items: items || [] });
    });
  };

  //
  // Listeners

  onSeriesRemoved = (event) => {
    if (!event.detail || event.detail.authorId === this.props.authorId) {
      this.fetch();
    }
  };

  onRestorePress = (id) => {
    this.setState({ restoringId: id });

    const { request } = createAjaxRequest({
      url: `/talearr/removedseries/${id}`,
      method: 'DELETE'
    });

    request.always(() => {
      this.setState({ restoringId: null });
      this.fetch();
      this.props.dispatchExecuteCommand({
        name: commandNames.REFRESH_AUTHOR,
        authorId: this.props.authorId
      });
    });
  };

  //
  // Render

  render() {
    const { items, restoringId } = this.state;

    if (!items.length) {
      return null;
    }

    return (
      <div className={styles.removed}>
        <div className={styles.heading}>{'Removed series'}</div>
        {
          items.map((item) => {
            return (
              <div key={item.id} className={styles.row}>
                <span className={styles.title}>{item.title}</span>
                <Button
                  kind={kinds.DEFAULT}
                  isDisabled={restoringId !== null}
                  title="Bring this series back on the author's next refresh"
                  onPress={() => this.onRestorePress(item.id)}
                >
                  {restoringId === item.id ? 'Restoring...' : 'Restore'}
                </Button>
              </div>
            );
          })
        }
      </div>
    );
  }
}

TalearrRemovedSeriesList.propTypes = {
  authorId: PropTypes.number.isRequired,
  dispatchExecuteCommand: PropTypes.func.isRequired
};

export default connect(null, { dispatchExecuteCommand: executeCommand })(TalearrRemovedSeriesList);
