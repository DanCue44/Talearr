import React, { Component } from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import createAjaxRequest from 'Utilities/createAjaxRequest';

const LOOKS = [
  { key: 'classic', value: 'Classic' },
  { key: 'new', value: 'New' }
];

// Talearr: Settings > UI > Look. Talearr ships two looks of the interface; this picks one for
// this install. The choice is saved at once and the page reloads, because the two looks are
// two builds. Hidden on an install that does not carry the new look.
class TalearrLook extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      look: null,
      isAvailable: false,
      isSaving: false,
      error: null
    };
  }

  componentDidMount() {
    this._isMounted = true;

    createAjaxRequest({ url: '/config/talearrlook' }).request.done((data) => {
      if (this._isMounted) {
        this.setState({ look: data.look, isAvailable: !!data.newLookAvailable });
      }
    });
  }

  componentWillUnmount() {
    this._isMounted = false;
  }

  //
  // Listeners

  onChange = ({ value }) => {
    if (value === this.state.look || this.state.isSaving) {
      return;
    }

    this.setState({ isSaving: true, error: null });

    createAjaxRequest({
      url: '/config/talearrlook/1',
      method: 'PUT',
      dataType: 'json',
      data: JSON.stringify({ id: 1, look: value })
    }).request.done(() => {
      window.location.reload();
    }).fail(() => {
      if (this._isMounted) {
        this.setState({ isSaving: false, error: 'The look could not be saved' });
      }
    });
  };

  //
  // Render

  render() {
    const { look, isAvailable, isSaving, error } = this.state;

    if (!look || !isAvailable) {
      return null;
    }

    return (
      <FormGroup>
        <FormLabel>{'Look'}</FormLabel>
        <FormInputGroup
          type={inputTypes.SELECT}
          name="talearrLook"
          helpText="Classic is the look Talearr has always had. New is the redesigned one. Changing it reloads the page; you can switch back here at any time."
          values={LOOKS}
          value={look}
          isDisabled={isSaving}
          errors={error ? [{ message: error }] : []}
          onChange={this.onChange}
        />
      </FormGroup>
    );
  }
}

export default TalearrLook;
