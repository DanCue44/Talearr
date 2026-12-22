// Talearr: builds the source tree of the new look. The classic look is frontend/src as it is.
// The new look is the same tree with every `X.new.ext` file put in place of `X.ext`, and the
// small square corners rounded. The copy goes to frontend/.newlook/src (not committed);
// webpack builds it into _output/UI/new when run with --env newLook.
const fs = require('fs');
const path = require('path');

const frontendFolder = path.join(__dirname, '..');
const srcFolder = path.join(frontendFolder, 'src');
const outFolder = path.join(frontendFolder, '.newlook', 'src');

const twinPattern = /\.new(\.[^./\\]+)$/;

function roundCorners(css) {
  return css
    .replace(/border-radius: (3|4)px;/g, 'border-radius: 8px;')
    .replace(/border-radius: 2px;/g, 'border-radius: 6px;');
}

function copyTree(from, to) {
  fs.mkdirSync(to, { recursive: true });

  const entries = fs.readdirSync(from, { withFileTypes: true });
  const names = new Set(entries.map((entry) => entry.name));

  entries.forEach((entry) => {
    const source = path.join(from, entry.name);

    if (entry.isDirectory()) {
      copyTree(source, path.join(to, entry.name));
      return;
    }

    // Typings are written again by the build, for the classes the new look really has.
    if (entry.name.endsWith('.css.d.ts')) {
      return;
    }

    // A classic file that has a twin is left out; the twin takes its name.
    const twinName = entry.name.replace(/(\.[^./\\]+)$/, '.new$1');
    if (!twinPattern.test(entry.name) && names.has(twinName)) {
      return;
    }

    const targetName = entry.name.replace(twinPattern, '$1');
    const target = path.join(to, targetName);

    if (targetName.endsWith('.css')) {
      fs.writeFileSync(target, roundCorners(fs.readFileSync(source, 'utf8')));
    } else {
      fs.copyFileSync(source, target);
    }
  });
}

fs.rmSync(path.join(frontendFolder, '.newlook'), { recursive: true, force: true });
copyTree(srcFolder, outFolder);

console.log('New look source:', outFolder);
