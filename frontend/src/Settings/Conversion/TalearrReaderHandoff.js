import React, { Component } from 'react';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import { kinds } from 'Helpers/Props';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import styles from './TalearrReaderHandoff.css';

const LEGEND = 'Reader folder deliveries';

function readError(xhr, fallback) {
  const body = xhr && xhr.responseJSON;
  if (Array.isArray(body) && body.length) {
    return body.map((e) => e.errorMessage).join(' ');
  }

  return (body && body.message) || fallback;
}

// Talearr: the Reader hand-off setting moved to Settings > Connect as the Reader Folder
// connection. This section keeps the list of copies that failed, with a retry button.
class TalearrReaderHandoff extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      failures: [],
      isRetrying: false,
      retryResult: null
    };
  }

  componentDidMount() {
    this.fetchFailures();
  }

  fetchFailures = () => {
    const { request } = createAjaxRequest({ url: '/config/talearrreaderhandoff/failures' });

    request.done((failures) => {
      this.setState({ failures: failures || [] });
    });
  };

  //
  // Listeners

  onRetryPress = () => {
    this.setState({ isRetrying: true, retryResult: null });

    const { request } = createAjaxRequest({
      url: '/config/talearrreaderhandoff/retry',
      method: 'POST',
      dataType: 'json'
    });

    request.done((retryResult) => {
      this.setState({ isRetrying: false, retryResult });
      this.fetchFailures();
    });

    request.fail((xhr) => {
      this.setState({ isRetrying: false, retryResult: { error: readError(xhr, 'The retry could not be run.') } });
    });
  };

  //
  // Render

  render() {
    const {
      failures,
      isRetrying,
      retryResult
    } = this.state;

    return (
      <FieldSet legend={LEGEND}>
        <div className={styles.help}>
          {'To copy imported ebooks to a folder a reader app watches, such as the Calibre-Web Automated ingest folder, add a Reader Folder connection in '}
          <Link to="/settings/connect">{'Settings > Connect'}</Link>
          {'. Copies that failed are listed here.'}
        </div>

        {
          failures.length ?
            <Alert kind={kinds.WARNING}>
              <div>
                {failures.length === 1 ? '1 ebook could not be copied:' : `${failures.length} ebooks could not be copied:`}
              </div>
              <ul className={styles.failures}>
                {
                  failures.slice(0, 10).map((f) => {
                    return (
                      <li key={`${f.bookFileId}-${f.target}`}>
                        {`${f.title || f.fileName}${f.folder ? ` (${f.folder})` : ''}: ${f.error || 'unknown error'}`}
                        {f.attempts > 1 ? ` (${f.attempts} tries)` : ''}
                      </li>
                    );
                  })
                }
              </ul>
              {failures.length > 10 ? <div>{`And ${failures.length - 10} more.`}</div> : null}
            </Alert> :
            <div className={styles.help}>{'No failed copies.'}</div>
        }

        {
          retryResult ?
            <Alert kind={retryResult.error || retryResult.failed ? kinds.WARNING : kinds.SUCCESS}>
              {
                retryResult.error ||
                `Sent ${retryResult.sent}, still failing ${retryResult.failed}${retryResult.removed ? `, ${retryResult.removed} no longer in the library or folder list` : ''}.`
              }
            </Alert> :
            null
        }

        {
          failures.length ?
            <div className={styles.actions}>
              <SpinnerButton
                isSpinning={isRetrying}
                onPress={this.onRetryPress}
              >
                {'Retry failed copies'}
              </SpinnerButton>
            </div> :
            null
        }
      </FieldSet>
    );
  }
}

export default TalearrReaderHandoff;
