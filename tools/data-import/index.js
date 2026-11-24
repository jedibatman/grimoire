// Lets `node --test tools/data-import` run the whole suite: Node resolves the directory to
// this file, which loads every *.test.mjs beside it.
const { readdirSync } = require('node:fs')

for (const file of readdirSync(__dirname).filter((name) => name.endsWith('.test.mjs')).sort()) {
  require(`./${file}`)
}
