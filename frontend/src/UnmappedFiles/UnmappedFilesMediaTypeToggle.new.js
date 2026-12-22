import PropTypes from 'prop-types';
import React from 'react';
import SegmentedToggle from 'Components/Form/SegmentedToggle';
import TalearrFormatIcon from 'Components/TalearrFormatIcon';
import styles from './UnmappedFilesMediaTypeToggle.css';

function UnmappedFilesMediaTypeToggle(props) {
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

UnmappedFilesMediaTypeToggle.propTypes = {
  selectedMediaType: PropTypes.oneOf(['all', 'audiobook', 'ebook']).isRequired,
  onMediaTypeChange: PropTypes.func.isRequired
};

export default UnmappedFilesMediaTypeToggle;
