import PropTypes from 'prop-types';
import React, { Component } from 'react';
import { connect } from 'react-redux';
import Alert from 'Components/Alert';
import TextInput from 'Components/Form/TextInput';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { icons, kinds, sizes } from 'Helpers/Props';
import { fetchBooks } from 'Store/Actions/bookActions';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import styles from './TalearrChangeCoverModal.css';

function readError(xhr, fallback) {
  const body = xhr && xhr.responseJSON;
  return (body && body.message) || fallback;
}

class TalearrChangeCoverModal extends Component {
  state = { isFetching: false, isSaving: false, error: null, term: '', link: '', covers: [], chosenUrl: null, failedSources: [], hidden: [], selection: null, filter: null };

  componentDidMount() {
    if (this.props.isOpen) {
      this.fetchCovers();
    }
  }

  componentDidUpdate(prevProps) {
    if (this.props.isOpen && (!prevProps.isOpen || prevProps.bookId !== this.props.bookId)) {
      this.fetchCovers();
    } else if (!this.props.isOpen && prevProps.isOpen) {
      this.requestId++;
      this.selectCover(null);
    }
  }

  componentWillUnmount() {
    this.requestId++;
    this.revokePreview();
  }

  requestId = 0;

  fileInput = React.createRef();

  revokePreview = () => {
    if (this.previewUrl) {
      URL.revokeObjectURL(this.previewUrl);
      this.previewUrl = null;
    }
  };

  selectCover = (selection) => {
    this.revokePreview();
    if (selection && selection.file) {
      this.previewUrl = URL.createObjectURL(selection.file);
      selection = { ...selection, previewUrl: this.previewUrl };
    }
    this.setState({ selection });
  };

  selectFile = (file) => {
    if (file && file.type.startsWith('image/')) {
      this.selectCover({ file, sourceName: 'From this computer', title: file.name });
    }
  };

  fetchCovers = (term) => {
    const id = ++this.requestId;
    this.selectCover(null);
    this.setState({ isFetching: true, isSaving: false, error: null, covers: [], hidden: [], link: '', filter: null, chosenUrl: null });
    const query = term === undefined ? '' : `?term=${encodeURIComponent(term)}`;
    const { request } = createAjaxRequest({ url: `/talearr/cover/${this.props.bookId}${query}` });
    request.done((data) => {
      if (id !== this.requestId || !this.props.isOpen) {
        return;
      }
      const covers = data.covers || [];
      this.selectCover(covers.find((cover) => cover.url === data.chosenUrl) || null);
      this.setState({ isFetching: false, term: data.term || '', covers, chosenUrl: data.chosenUrl, failedSources: data.failedSources || [] });
    });
    request.fail((xhr) => {
      if (id !== this.requestId || !this.props.isOpen) {
        return;
      }
      this.setState({ isFetching: false, error: readError(xhr, 'Unable to load covers') });
    });
  };

  save = (method) => {
    const id = ++this.requestId;
    const { selection } = this.state;
    this.setState({ isSaving: true, error: null });
    const options = { url: `/talearr/cover/${this.props.bookId}`, method, dataType: 'json' };
    if (method === 'PUT') {
      options.data = JSON.stringify({ url: selection.url });
    } else if (method === 'POST') {
      const formData = new FormData();
      formData.append('file', selection.file);
      options.url += '/upload';
      options.data = formData;
      options.processData = false;
      options.contentType = false;
    }
    const { request } = createAjaxRequest(options);
    request.done(() => {
      this.props.dispatchFetchBooks({ authorId: this.props.authorId });
      if (id !== this.requestId || !this.props.isOpen) {
        return;
      }
      this.setState({ isSaving: false });
      this.props.onModalClose();
    });
    request.fail((xhr) => {
      if (id !== this.requestId || !this.props.isOpen) {
        return;
      }
      this.setState({ isSaving: false, error: readError(xhr, 'Unable to change the cover') });
    });
  };

  onSearch = (event) => {
    event.preventDefault();
    this.fetchCovers(this.state.term);
  };

  onLink = (event) => {
    event.preventDefault();
    const url = this.state.link.trim();
    if (url) {
      this.selectCover({ url, previewUrl: url, sourceName: 'From a link', title: url });
    }
  };

  render() {
    const { isOpen, onModalClose } = this.props;
    const { isFetching, isSaving, error, term, link, covers, chosenUrl, failedSources, hidden, selection, filter } = this.state;
    const visible = covers.map((cover, index) => ({ cover, index })).filter(({ index }) => !hidden.includes(index));
    const groups = [];
    visible.forEach(({ cover }) => {
      let group = groups.find((item) => item.name === cover.sourceName);
      if (!group) {
        group = { name: cover.sourceName, count: 0 };
        groups.push(group);
      }
      group.count++;
    });
    const current = selection && selection.url && selection.url === chosenUrl;
    return (
      <Modal
        isOpen={isOpen}
        size={sizes.LARGE}
        onModalClose={onModalClose}
      >
        <ModalContent onModalClose={onModalClose}>
          <ModalHeader>{'Change cover'}</ModalHeader>
          <ModalBody>
            <div
              className={styles.layout}
              onDragOver={(event) => event.preventDefault()}
              onDrop={(event) => {
                event.preventDefault();
                this.selectFile(Array.from(event.dataTransfer.files).find((file) => file.type.startsWith('image/')));
              }}
            >
              <div className={styles.left}>
                {selection ? (
                  <img
                    className={styles.largeImage}
                    src={selection.previewUrl}
                    alt={selection.title}
                  />
                ) : <div className={styles.empty}>{'Pick a cover'}</div>}
                {selection && <div className={styles.source}>{selection.sourceName}</div>}
                {selection && <div className={styles.title}>{selection.title}</div>}
                {chosenUrl && chosenUrl.startsWith('upload:') && <div className={styles.note}>{'Now showing a cover you uploaded.'}</div>}
                <SpinnerButton
                  className={styles.use}
                  kind={kinds.PRIMARY}
                  isSpinning={isSaving}
                  isDisabled={!selection || isSaving || current}
                  onPress={() => this.save(selection.file ? 'POST' : 'PUT')}
                >
                  {current ? 'This is the current cover' : 'Use this cover'}
                </SpinnerButton>
                {chosenUrl && (
                  <Button
                    className={styles.fullWidth}
                    isDisabled={isSaving}
                    onPress={() => this.save('DELETE')}
                  >
                    {'Back to the automatic cover'}
                  </Button>
                )}
                <div className={styles.options}>
                  <div className={styles.option}>
                    <div className={styles.source}>{'From this computer'}</div>
                    <input ref={this.fileInput} className={styles.fileInput}
                      type="file" accept="image/jpeg,image/png,image/webp"
                      onChange={(event) => {
                        this.selectFile(event.target.files[0]);
                        event.target.value = '';
                      }}
                    />
                    <Button isDisabled={isSaving} onPress={() => this.fileInput.current.click()}>{'Browse for a file'}</Button>
                    <div className={styles.note}>{'Or drop an image anywhere in this window.'}</div>
                  </div>
                  <form className={styles.option} onSubmit={this.onLink}>
                    <label className={styles.source} htmlFor="coverLink">{'From a link'}</label>
                    <div className={styles.row}>
                      <TextInput id="coverLink" name="coverLink"
                        value={link} onChange={({ value }) => this.setState({ link: value })}
                      />
                      <Button type="submit" isDisabled={isSaving || !link.trim()}>{'Show it'}</Button>
                    </div>
                  </form>
                </div>
              </div>
              <div className={styles.right}>
                {error && <Alert className={styles.alert} kind={kinds.DANGER}>{error}</Alert>}
                <form className={styles.row} onSubmit={this.onSearch}>
                  <TextInput name="term" value={term}
                    onChange={({ value }) => this.setState({ term: value })}
                  />
                  <Button type="submit" isDisabled={isSaving}>{'Search'}</Button>
                </form>
                <div className={styles.filters}>
                  {[{ name: null, count: visible.length }, ...groups].map((group) => (
                    <Link key={group.name || 'all'} className={`${styles.pill} ${filter === group.name ? styles.activePill : ''}`}
                      aria-pressed={filter === group.name} onPress={() => this.setState({ filter: group.name })}
                    >
                      {`${group.name || 'All'} ${group.count}`}
                    </Link>
                  ))}
                </div>
                {isFetching && <LoadingIndicator />}
                {!isFetching && !visible.length && <div>{'No covers found.'}</div>}
                {!isFetching && <div className={styles.grid}>
                  {visible.filter(({ cover }) => !filter || cover.sourceName === filter).map(({ cover, index }) => (
                    <Link key={index} className={`${styles.cover} ${selection === cover ? styles.selected : ''}`}
                      aria-pressed={selection === cover} isDisabled={isSaving}
                      onPress={() => this.selectCover(cover)}
                    >
                      <div className={styles.imageWrap}>
                        <img className={styles.image} src={cover.previewUrl}
                          alt={cover.title} loading="lazy"
                          onError={() => this.setState((state) => ({ hidden: [...state.hidden, index] }))}
                        />
                        {selection === cover && <span className={styles.badge}><Icon name={icons.CHECK} size={12} /></span>}
                      </div>
                      <div className={styles.coverSource}>{cover.sourceName}</div>
                    </Link>
                  ))}
                </div>}
                {!isFetching && failedSources.length > 0 && <div className={styles.note}>{`Could not reach: ${failedSources.join(', ')}`}</div>}
              </div>
            </div>
          </ModalBody>
          <ModalFooter><Button onPress={onModalClose}>{'Close'}</Button></ModalFooter>
        </ModalContent>
      </Modal>
    );
  }
}

TalearrChangeCoverModal.propTypes = {
  isOpen: PropTypes.bool.isRequired,
  bookId: PropTypes.number.isRequired,
  authorId: PropTypes.number.isRequired,
  onModalClose: PropTypes.func.isRequired,
  dispatchFetchBooks: PropTypes.func.isRequired
};

export default connect(null, { dispatchFetchBooks: fetchBooks })(TalearrChangeCoverModal);
