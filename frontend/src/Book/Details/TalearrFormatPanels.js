import classNames from 'classnames';
import PropTypes from 'prop-types';
import React from 'react';
import { FormatLine, getState } from 'Book/Index/TalearrFormatLines';
import Link from 'Components/Link/Link';
import TalearrFormatIcon from 'Components/TalearrFormatIcon';
import formatBytes from 'Utilities/Number/formatBytes';
import styles from './TalearrFormatPanels.css';

const STATUS = {
  have: 'In the library',
  wanted: 'Wanted',
  none: 'Not wanted'
};

function getDetail(format, state) {
  if (state === 'have') {
    const files = format.fileCount === 1 ? '1 file' : `${format.fileCount} files`;

    return format.sizeOnDisk ? `${files}, ${formatBytes(format.sizeOnDisk)}` : files;
  }

  return state === 'wanted' ?
    'Talearr is looking for it' :
    'Turn on monitoring to have Talearr look for it';
}

// Talearr: the two formats of a book side by side. The one being shown is filled; the other
// one opens that format's files, search and editions.
function TalearrFormatPanels({ formats, mediaType, onFormatChange }) {
  const current = mediaType === 'ebook' ? 'ebook' : 'audiobook';

  return (
    <div className={styles.panels}>
      {
        ['audiobook', 'ebook'].map((type) => {
          const format = formats.find((f) => f.mediaType === type);
          const isCurrent = type === current;
          const name = type === 'ebook' ? 'Ebook' : 'Audiobook';

          if (!format) {
            return (
              <div
                key={type}
                className={classNames(styles.panel, styles.missing)}
              >
                <div className={styles.heading}>
                  <TalearrFormatIcon mediaType={type} />
                  <span className={styles.name}>{name}</span>
                </div>

                <div className={styles.detail}>
                  {`This book is not in the library as an ${type === 'ebook' ? 'ebook' : 'audiobook'}`}
                </div>
              </div>
            );
          }

          const state = getState(format);

          const body = (
            <>
              <div className={styles.heading}>
                <TalearrFormatIcon mediaType={type} />
                <span className={styles.name}>{name}</span>
                <span className={classNames(styles.status, styles[state])}>{STATUS[state]}</span>
              </div>

              <FormatLine
                mediaType={type}
                state={state}
              />

              <div className={styles.detail}>{getDetail(format, state)}</div>
            </>
          );

          if (isCurrent) {
            return (
              <div
                key={type}
                className={classNames(styles.panel, styles.isCurrent)}
                aria-current="true"
              >
                {body}
              </div>
            );
          }

          return (
            <Link
              key={type}
              className={styles.panel}
              title={`Show the ${name.toLowerCase()}`}
              onPress={() => onFormatChange(type)}
            >
              {body}
            </Link>
          );
        })
      }
    </div>
  );
}

TalearrFormatPanels.propTypes = {
  formats: PropTypes.arrayOf(PropTypes.shape({
    mediaType: PropTypes.string.isRequired,
    hasFile: PropTypes.bool,
    monitored: PropTypes.bool,
    fileCount: PropTypes.number,
    sizeOnDisk: PropTypes.number
  })).isRequired,
  mediaType: PropTypes.string,
  onFormatChange: PropTypes.func.isRequired
};

export default TalearrFormatPanels;
