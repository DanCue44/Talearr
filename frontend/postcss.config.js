const reload = require('require-nocache')(module);

const path = require('path');

// Talearr: the new look is built from its own copy of the tree (build/prepareNewLook.js).
const srcPath = process.env.TALEARR_UI_SRC || 'frontend/src';
const srcFolder = path.resolve(__dirname, '..', srcPath);

const cssVarsFiles = [
  'Styles/Variables/dimensions',
  'Styles/Variables/fonts',
  'Styles/Variables/animations',
  'Styles/Variables/zIndexes'
].map((file) => require.resolve(path.join(srcFolder, file)));

const mixinsFiles = [
  `${srcPath}/Styles/Mixins/cover.css`,
  `${srcPath}/Styles/Mixins/linkOverlay.css`,
  `${srcPath}/Styles/Mixins/scroller.css`,
  `${srcPath}/Styles/Mixins/truncate.css`
];

module.exports = {
  plugins: [
    ['postcss-mixins', {
      mixinsFiles
    }],
    ['postcss-simple-vars', {
      variables: () =>
        cssVarsFiles.reduce((acc, vars) => {
          return Object.assign(acc, reload(vars));
        }, {})
    }],
    'postcss-color-function',
    'postcss-nested'
  ]
};
