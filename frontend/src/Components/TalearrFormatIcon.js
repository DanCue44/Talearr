import PropTypes from 'prop-types';
import React from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';

// Talearr: one icon per format, everywhere a format is shown (headphones or a book).
function TalearrFormatIcon({ mediaType, ...otherProps }) {
  const isEbook = mediaType === 'ebook';

  return (
    <Icon
      name={isEbook ? icons.BOOK : icons.HEADPHONES}
      title={isEbook ? 'Ebook' : 'Audiobook'}
      {...otherProps}
    />
  );
}

TalearrFormatIcon.propTypes = {
  mediaType: PropTypes.string.isRequired
};

export default TalearrFormatIcon;
