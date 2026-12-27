import _ from 'lodash';

export default function getIndexOfFirstCharacter(items, sortKey, character) {
  // The letter bars show capitals, the author sort names are kept in lower case
  const wanted = character.toUpperCase();

  return _.findIndex(items, (item) => {
    const firstCharacter = item[sortKey].charAt(0).toUpperCase();

    if (wanted === '#') {
      return !isNaN(firstCharacter);
    }

    return firstCharacter === wanted;
  });
}
