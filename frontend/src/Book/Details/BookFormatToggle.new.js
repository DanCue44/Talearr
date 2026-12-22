import PropTypes from 'prop-types';
import React from 'react';
import SegmentedToggle from 'Components/Form/SegmentedToggle';
import TalearrFormatIcon from 'Components/TalearrFormatIcon';
import styles from './BookFormatToggle.css';

// Talearr: an ebook and an audiobook of the same work share one book page; this switches
// the format-specific parts (monitoring, files, search, editions) between the two rows.
function BookFormatToggle({ mediaType, onFormatChange }) {
  const options = [
    {
      key: 'ebook',
      label: 'eBook',
      icon: <TalearrFormatIcon mediaType="ebook" />
    },
    {
      key: 'audiobook',
      label: 'Audiobook',
      icon: <TalearrFormatIcon mediaType="audiobook" />
    }
  ];

  return (
    <div className={styles.container}>
      <SegmentedToggle
        value={mediaType === 'ebook' ? 'ebook' : 'audiobook'}
        options={options}
        onChange={onFormatChange}
      />
    </div>
  );
}

BookFormatToggle.propTypes = {
  mediaType: PropTypes.string,
  onFormatChange: PropTypes.func.isRequired
};

export default BookFormatToggle;
