import classNames from 'classnames';
import PropTypes from 'prop-types';
import React from 'react';
import styles from './TalearrFormatLines.css';

// Bar heights of the audiobook line, so every card draws the same wave.
const WAVE = [3, 6, 4, 8, 5, 9, 6, 3, 7, 9, 5, 8, 4, 6, 9, 7, 4, 8, 5, 3, 7, 6, 9, 4, 8, 5, 6, 3, 7, 5];

const AUDIO_PATH = WAVE.map((height, index) => `M${(4 * index) + 2} ${5 - (height / 2)}v${height}`).join('');

const EBOOK_PATH = [0, 24, 48, 72, 96]
  .map((x) => `M${x} 2h20M${x} 5h20M${x} 8h12`)
  .join('');

export function getState({ hasFile, monitored, isDownloading }) {
  // A file wins: a book that is in the library and being upgraded still reads as in the library.
  if (hasFile) {
    return 'have';
  }

  if (isDownloading) {
    return 'downloading';
  }

  return monitored ? 'wanted' : 'none';
}

const STATE_TEXT = {
  have: 'in the library',
  downloading: 'downloading',
  wanted: 'wanted',
  none: 'not wanted'
};

export function FormatLine({ mediaType, state }) {
  const isAudio = mediaType === 'audiobook';
  const label = `${isAudio ? 'Audiobook' : 'Ebook'} ${STATE_TEXT[state]}`;

  let path = isAudio ? AUDIO_PATH : EBOOK_PATH;
  let strokeWidth = isAudio ? 2 : 1.6;

  if (state === 'none') {
    path = 'M0 5h120';
    strokeWidth = 1;
  }

  return (
    <svg
      className={classNames(
        styles.line,
        isAudio ? styles.audio : styles.ebook,
        styles[state]
      )}
      role="img"
      aria-label={label}
      viewBox="0 0 120 10"
      preserveAspectRatio="none"
    >
      <title>{label}</title>
      {state === 'downloading' ? (
        <>
          <svg
            width="60%"
            height="100%"
            viewBox="0 0 72 10"
            preserveAspectRatio="none"
          >
            <path
              d={path}
              strokeWidth={strokeWidth}
            />
          </svg>
          <svg
            x="60%"
            width="40%"
            height="100%"
            viewBox="72 0 48 10"
            preserveAspectRatio="none"
            opacity="0.32"
          >
            <path
              d={path}
              strokeWidth={strokeWidth}
            />
          </svg>
        </>
      ) : (
        <path d={path} strokeWidth={strokeWidth} />
      )}
    </svg>
  );
}

FormatLine.propTypes = {
  mediaType: PropTypes.string.isRequired,
  state: PropTypes.string.isRequired
};

// Talearr: two lines under a cover. A sound wave for the audiobook and a text line for the
// ebook: full when the format is in the library, faint when it is wanted, a hairline when
// it is not wanted. A book listed in one format only shows that format's line.
function TalearrFormatLines({ className, formats }) {
  const byType = {};

  (formats || []).forEach((format) => {
    byType[format.mediaType === 'ebook' ? 'ebook' : 'audiobook'] = format;
  });

  return (
    <div className={classNames(styles.lines, className)}>
      {
        ['audiobook', 'ebook'].map((mediaType) => {
          return (
            <FormatLine
              key={mediaType}
              mediaType={mediaType}
              state={byType[mediaType] ? getState(byType[mediaType]) : 'none'}
            />
          );
        })
      }
    </div>
  );
}

TalearrFormatLines.propTypes = {
  className: PropTypes.string,
  formats: PropTypes.arrayOf(PropTypes.shape({
    mediaType: PropTypes.string.isRequired,
    hasFile: PropTypes.bool,
    isDownloading: PropTypes.bool,
    monitored: PropTypes.bool
  }))
};

export default TalearrFormatLines;
