// Talearr #38: the MP3 quality stands for every lossy audio type but M4B, so an M4A file was
// labeled MP3. The label names the file's own type, quality profiles keep using the quality.
const lossyAudioTypes = ['aac', 'm4a', 'm4p', 'mp4', 'mp4a', 'mka', 'ogg', 'oga', 'opus', 'wma'];

function getFileTypeName(qualityName, path) {
  if (qualityName !== 'MP3' || !path) {
    return qualityName;
  }

  const extension = path.slice(path.lastIndexOf('.') + 1).toLowerCase();

  return lossyAudioTypes.includes(extension) ? extension.toUpperCase() : qualityName;
}

export default getFileTypeName;
