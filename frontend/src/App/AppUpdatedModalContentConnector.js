import { connect } from 'react-redux';
import { createSelector } from 'reselect';
import AppUpdatedModalContent from './AppUpdatedModalContent';

function createMapStateToProps() {
  return createSelector(
    (state) => state.app.version,
    (state) => state.app.talearrVersion,
    (version, talearrVersion) => {
      return {
        version: talearrVersion || version
      };
    }
  );
}

export default connect(createMapStateToProps)(AppUpdatedModalContent);
