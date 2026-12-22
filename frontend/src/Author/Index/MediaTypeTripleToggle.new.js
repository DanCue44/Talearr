import PropTypes from 'prop-types';
import React from 'react';
import SegmentedToggle from 'Components/Form/SegmentedToggle';
import TalearrFormatIcon from 'Components/TalearrFormatIcon';
import styles from './MediaTypeTripleToggle.css';

function MediaTypeTripleToggle(props) {
  const {
    selectedMediaType,
    onMediaTypeChange
  } = props;

  const options = [
    {
      key: 'all',
      label: 'All'
    },
    {
      key: 'ebook',
      label: 'eBooks',
      icon: <TalearrFormatIcon mediaType="ebook" />
    },
    {
      key: 'audiobook',
      label: 'Audiobooks',
      icon: <TalearrFormatIcon mediaType="audiobook" />
    }
  ];

  return (
    <div className={styles.toggleContainer}>
      <SegmentedToggle
        value={selectedMediaType}
        options={options}
        onChange={onMediaTypeChange}
      />
    </div>
  );
}

MediaTypeTripleToggle.propTypes = {
  selectedMediaType: PropTypes.oneOf(['audiobook', 'all', 'ebook']).isRequired,
  onMediaTypeChange: PropTypes.func.isRequired
};

export default MediaTypeTripleToggle;
