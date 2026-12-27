import PropTypes from 'prop-types';
import React from 'react';
import Button from 'Components/Link/Button';
import InlineMarkdown from 'Components/Markdown/InlineMarkdown';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './AppUpdatedModalContent.css';

const changelogUrl = 'https://github.com/DanCue44/Talearr/blob/main/CHANGELOG.md';

// Talearr: the update list the app fetches is Chaptarr's, so the changes are one link away instead
function AppUpdatedModalContent(props) {
  const {
    version,
    onModalClose
  } = props;

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>
        {translate('AppUpdated', { appName: 'Talearr' })}
      </ModalHeader>

      <ModalBody>
        <div>
          <InlineMarkdown data={translate('AppUpdatedVersion', { appName: 'Talearr', version })} blockClassName={styles.version} />
        </div>
      </ModalBody>

      <ModalFooter>
        <Button
          to={changelogUrl}
        >
          {translate('RecentChanges')}
        </Button>

        <Button
          kind={kinds.PRIMARY}
          onPress={onModalClose}
        >
          {translate('Reload')}
        </Button>
      </ModalFooter>
    </ModalContent>
  );
}

AppUpdatedModalContent.propTypes = {
  version: PropTypes.string.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default AppUpdatedModalContent;
