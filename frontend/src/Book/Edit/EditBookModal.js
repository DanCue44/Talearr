import PropTypes from 'prop-types';
import React, { useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalHeader from 'Components/Modal/ModalHeader';
import { updateItem } from 'Store/Actions/baseActions';
import createAjaxRequest from 'Utilities/createAjaxRequest';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import EditBookModalContentConnector from './EditBookModalContentConnector';

function EditBookLoader({ bookId, onModalClose }) {
  const dispatch = useDispatch();
  const book = useSelector(({ books }) => books.items[books.itemMap?.[bookId]]);
  const [editions, setEditions] = useState(null);
  const [error, setError] = useState(null);

  useEffect(() => {
    let active = true;
    const bookRequest = createAjaxRequest({ url: `/book/${bookId}` });
    const editionRequest = createAjaxRequest({ url: '/edition', data: { bookId } });

    Promise.all([bookRequest.request, editionRequest.request])
      .then(([record, rows]) => {
        if (active) {
          dispatch(updateItem({ section: 'books', ...record }));
          setEditions(rows);
        }
      })
      .catch((xhr) => {
        if (active) {
          setError(getErrorMessage(xhr, 'Unable to load the book and its editions.'));
        }
      });

    return () => {
      active = false;
      bookRequest.abortRequest();
      editionRequest.abortRequest();
    };
  }, [bookId, dispatch]);

  if (editions && book) {
    return (
      <EditBookModalContentConnector
        bookId={bookId}
        authorId={book.authorId}
        book={book}
        editions={editions}
        onModalClose={onModalClose}
      />
    );
  }

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{translate('EditBook')}</ModalHeader>
      <ModalBody>
        {error || (editions ? translate('SorryThatBookCannotBeFound') : <LoadingIndicator />)}
      </ModalBody>
    </ModalContent>
  );
}

EditBookLoader.propTypes = {
  bookId: PropTypes.number.isRequired,
  onModalClose: PropTypes.func.isRequired
};

function EditBookModal({ bookId, isOpen, onModalClose }) {
  return (
    <Modal
      isOpen={isOpen}
      onModalClose={onModalClose}
    >
      <EditBookLoader
        key={bookId}
        bookId={bookId}
        onModalClose={onModalClose}
      />
    </Modal>
  );
}

EditBookModal.propTypes = {
  bookId: PropTypes.number.isRequired,
  isOpen: PropTypes.bool.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default EditBookModal;
