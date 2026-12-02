const fs = require('node:fs');
const path = require('node:path');
const ts = require('../travel_planner_web/node_modules/typescript');
module.exports = function load(file) {
  const js = ts.transpileModule(fs.readFileSync(file, 'utf8'), {
    compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 }
  }).outputText;
  const loaded = { exports: {} };
  new Function('exports', 'module', 'require', js)(loaded.exports, loaded, name =>
    name.startsWith('.') ? load(path.resolve(path.dirname(file), name + '.ts')) : require(name));
  return loaded.exports;
};
