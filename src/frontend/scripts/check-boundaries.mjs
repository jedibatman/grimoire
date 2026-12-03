import assert from 'node:assert/strict'
import { mkdir, readFile, rm, rmdir, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

import { ESLint } from 'eslint'

const frontendRoot = fileURLToPath(new URL('..', import.meta.url))
const generatedFixture = join(
  frontendRoot,
  'src/api/generated/__boundary_validation_fixture__.ts',
)
const eslint = new ESLint({ cwd: frontendRoot })
const dynamicImportSourceMessage =
  'Dynamic import sources must be ordinary string literals so architecture boundaries remain analyzable.'
const collectionEntrypoint = 'src/features/collection/index.ts'
const deckEntrypoint = 'src/features/decks/index.ts'
const analyticsEntrypoint = 'src/features/analytics/index.ts'
const playtestEntrypoint = 'src/features/playtest/index.ts'
const glossaryEntrypoint = 'src/features/glossary/index.ts'
const accountsEntrypoint = 'src/features/accounts/index.ts'
const homeEntrypoint = 'src/features/home/index.ts'
/** A feature that does not exist yet: the entrypoint rule selects files by pattern. */
const newFeatureEntrypoint = 'src/features/boundary-validation/index.ts'
const entrypointMessage =
  'Feature entrypoints (src/features/*/index.ts) are initial JavaScript: use only `import type`, `import()` loaders, and static value imports from the allowlist in eslint.config.js, never another static value import or re-export.'

async function lint(source, relativeFilePath) {
  const [result] = await eslint.lintText(source, {
    filePath: join(frontendRoot, relativeFilePath),
  })

  assert.ok(result, `ESLint returned no result for ${relativeFilePath}`)
  return result
}

async function expectBoundaryViolation(name, source, relativeFilePath) {
  const result = await lint(source, relativeFilePath)
  const violations = result.messages.filter(
    ({ ruleId }) => ruleId === 'boundaries/dependencies',
  )

  assert.equal(
    violations.length,
    1,
    `${name} should produce one boundaries/dependencies error:\n${JSON.stringify(result.messages, null, 2)}`,
  )
}

async function expectAllowed(name, source, relativeFilePath) {
  const result = await lint(source, relativeFilePath)

  assert.deepEqual(
    result.messages,
    [],
    `${name} should be allowed:\n${JSON.stringify(result.messages, null, 2)}`,
  )
}

async function expectDynamicImportSyntaxViolation(name, source, relativeFilePath) {
  const result = await lint(source, relativeFilePath)
  const violations = result.messages.filter(
    ({ ruleId, message }) =>
      ruleId === 'no-restricted-syntax' && message === dynamicImportSourceMessage,
  )

  assert.equal(
    violations.length,
    1,
    `${name} should produce the intentional dynamic-import syntax error:\n${JSON.stringify(result.messages, null, 2)}`,
  )
}

async function expectEntrypointViolation(name, source, relativeFilePath = collectionEntrypoint) {
  const result = await lint(source, relativeFilePath)
  const violations = result.messages.filter(
    ({ ruleId, message }) =>
      ruleId === 'no-restricted-syntax' && message === entrypointMessage,
  )

  assert.equal(
    violations.length,
    1,
    `${name} should produce one entrypoint error:\n${JSON.stringify(result.messages, null, 2)}`,
  )
}

await mkdir(dirname(generatedFixture), { recursive: true })

try {
  await writeFile(generatedFixture, 'export const boundaryValidationFixture = true\n', {
    flag: 'wx',
  })

  await expectBoundaryViolation(
    'relative static cross-feature import',
    "import '../home'\n",
    'src/features/boundary-validation/probe.ts',
  )
  await expectBoundaryViolation(
    'aliased dynamic cross-feature import',
    "void import('@/features/home')\n",
    'src/features/boundary-validation/probe.ts',
  )
  await expectBoundaryViolation(
    'feature implementation entrypoint bypass',
    "import '@/features/home/HomeView.vue'\n",
    'src/app/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'relative static generated API bypass',
    "import '../api/generated/__boundary_validation_fixture__'\n",
    'src/app/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'aliased dynamic generated API bypass',
    "void import('@/api/generated/__boundary_validation_fixture__')\n",
    'src/app/boundary-validation.ts',
  )
  await expectDynamicImportSyntaxViolation(
    'relative template-literal cross-feature bypass',
    'void import(`../home`)\n',
    'src/features/boundary-validation/probe.ts',
  )
  await expectDynamicImportSyntaxViolation(
    'aliased template-literal feature implementation bypass',
    'void import(`@/features/home/HomeView.vue`)\n',
    'src/app/boundary-validation.ts',
  )
  await expectDynamicImportSyntaxViolation(
    'computed dynamic import bypass',
    "const source = '@/features/home'\nvoid import(source)\n",
    'src/app/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'admin feature importing another feature',
    "import '@/features/catalog'\n",
    'src/features/admin/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'admin view implementation bypass',
    "void import('@/features/admin/AdminConsoleView.vue')\n",
    'src/app/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'admin feature generated API bypass',
    "import '@/api/generated/__boundary_validation_fixture__'\n",
    'src/features/admin/boundary-validation.ts',
  )
  // Any adapter module is public; the transport client is not.
  await expectBoundaryViolation(
    'feature import of the transport client',
    "import { apiClient } from '@/api/client'\nexport const client = apiClient\n",
    'src/features/admin/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'app import of the transport client',
    "void import('@/api/client')\n",
    'src/app/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'feature import of an adapter test',
    "import '@/api/admin.test'\n",
    'src/features/admin/boundary-validation.ts',
  )
  await expectAllowed(
    'feature import of one adapter module',
    "import { setProductEventsEnabled } from '@/api/productEvents'\nexport const toggle = setProductEventsEnabled\n",
    'src/features/admin/boundary-validation.ts',
  )
  await expectAllowed(
    'admin adapter module import',
    "import '@/api/admin'\n",
    'src/features/admin/boundary-validation.ts',
  )
  await expectAllowed(
    'public feature entrypoint',
    "void import('@/features/home')\n",
    'src/app/boundary-validation.ts',
  )
  await expectAllowed(
    'admin public entrypoint',
    "void import('@/features/admin')\n",
    'src/app/boundary-validation.ts',
  )
  await expectAllowed(
    'API adapter access to generated transport code',
    "import './generated/__boundary_validation_fixture__'\n",
    'src/api/boundary-validation.ts',
  )

  // Every feature entrypoint is initial JavaScript: only type imports, import() loaders, and the
  // allowlisted value imports pass. The rule selects entrypoints by pattern, new ones included.
  await expectAllowed(
    'current accounts entrypoint, with its allowlisted value imports',
    await readFile(join(frontendRoot, accountsEntrypoint), 'utf8'),
    accountsEntrypoint,
  )
  await expectAllowed(
    'current home entrypoint',
    await readFile(join(frontendRoot, homeEntrypoint), 'utf8'),
    homeEntrypoint,
  )
  await expectAllowed(
    'new feature entrypoint importing an allowlisted module by value',
    "import type { RouteRecordRaw } from 'vue-router'\nimport { isSafeReturnPath } from '@/api'\nexport const routes: RouteRecordRaw[] = []\nexport const safe = isSafeReturnPath\n",
    newFeatureEntrypoint,
  )
  await expectEntrypointViolation(
    'new feature entrypoint importing its own view by value',
    "import ProbeView from './ProbeView.vue'\nexport const view = ProbeView\n",
    newFeatureEntrypoint,
  )
  await expectEntrypointViolation(
    'new feature entrypoint importing a lazy-only shared module by value',
    "import { cardName } from '@/shared/cards/presentation'\nexport const name = cardName\n",
    newFeatureEntrypoint,
  )
  await expectEntrypointViolation(
    'accounts entrypoint importing its own module by value',
    "import { accountQueries } from './queries'\nexport const queries = accountQueries\n",
    accountsEntrypoint,
  )
  await expectEntrypointViolation(
    'accounts entrypoint importing a shared card view by value',
    "import ManaSymbols from '@/shared/cards/ManaSymbols.vue'\nexport const symbols = ManaSymbols\n",
    accountsEntrypoint,
  )
  await expectEntrypointViolation(
    'accounts entrypoint re-exporting an allowlisted module',
    "export { isSafeReturnPath } from '@/api'\n",
    accountsEntrypoint,
  )
  await expectEntrypointViolation(
    'collection entrypoint re-exporting a .vue component',
    "export { default as CollectionListView } from './CollectionListView.vue'\n",
  )
  await expectEntrypointViolation(
    'collection entrypoint importing a .vue component by value',
    "import CollectionListView from './CollectionListView.vue'\nexport const view = CollectionListView\n",
  )
  await expectEntrypointViolation(
    'collection entrypoint re-exporting a whole module',
    "export * from './queries'\n",
  )
  await expectDynamicImportSyntaxViolation(
    'collection entrypoint template-literal import',
    'export const load = () => import(`./CollectionListView.vue`)\n',
    collectionEntrypoint,
  )
  await expectAllowed(
    'current collection entrypoint',
    await readFile(join(frontendRoot, collectionEntrypoint), 'utf8'),
    collectionEntrypoint,
  )

  // The deck entrypoint is held to the same rule.
  await expectEntrypointViolation(
    'deck entrypoint importing a .vue component by value',
    "import DeckListView from './DeckListView.vue'\nexport const view = DeckListView\n",
    deckEntrypoint,
  )
  await expectAllowed(
    'current deck entrypoint',
    await readFile(join(frontendRoot, deckEntrypoint), 'utf8'),
    deckEntrypoint,
  )

  // So is the analytics entrypoint.
  await expectEntrypointViolation(
    'analytics entrypoint re-exporting the dashboard queries',
    "export * from './queries'\n",
    analyticsEntrypoint,
  )
  await expectAllowed(
    'current analytics entrypoint',
    await readFile(join(frontendRoot, analyticsEntrypoint), 'utf8'),
    analyticsEntrypoint,
  )

  // And the playtest entrypoint.
  await expectEntrypointViolation(
    'playtest entrypoint importing a .vue component by value',
    "import PlaytestView from './PlaytestView.vue'\nexport const view = PlaytestView\n",
    playtestEntrypoint,
  )
  await expectAllowed(
    'current playtest entrypoint',
    await readFile(join(frontendRoot, playtestEntrypoint), 'utf8'),
    playtestEntrypoint,
  )

  // And the glossary entrypoint.
  await expectEntrypointViolation(
    'glossary entrypoint importing a .vue component by value',
    "import GlossaryListView from './GlossaryListView.vue'\nexport const view = GlossaryListView\n",
    glossaryEntrypoint,
  )
  await expectEntrypointViolation(
    'glossary entrypoint re-exporting the query hooks',
    "export * from './useGlossary'\n",
    glossaryEntrypoint,
  )
  await expectAllowed(
    'current glossary entrypoint',
    await readFile(join(frontendRoot, glossaryEntrypoint), 'utf8'),
    glossaryEntrypoint,
  )

  // The catalog slot seam: the catalog renders what src/shared/catalogExtensions.ts keys carry and
  // never reaches the collection; only the app composes the collection's slot loaders.
  await expectBoundaryViolation(
    'catalog feature importing the collection slot loaders',
    "import { loadCatalogPrintAction } from '@/features/collection'\nexport const load = loadCatalogPrintAction\n",
    'src/features/catalog/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'catalog feature importing a collection slot component',
    "void import('@/features/collection/CatalogPrintAction.vue')\n",
    'src/features/catalog/boundary-validation.ts',
  )
  await expectBoundaryViolation(
    'app importing a collection slot component past its loader',
    "import CatalogListContext from '@/features/collection/CatalogListContext.vue'\nexport const slot = CatalogListContext\n",
    'src/app/boundary-validation.ts',
  )
  await expectAllowed(
    'catalog feature injecting a slot key from the shared seam',
    "import { inject } from 'vue'\nimport { catalogPrintActionSlotKey } from '@/shared/catalogExtensions'\nexport const slot = inject(catalogPrintActionSlotKey, null)\n",
    'src/features/catalog/boundary-validation.ts',
  )
  await expectAllowed(
    'app providing a collection slot through its loader',
    "import { defineAsyncComponent, provide } from 'vue'\nimport { loadCatalogPrintAction } from '@/features/collection'\nimport { catalogPrintActionSlotKey } from '@/shared/catalogExtensions'\nprovide(catalogPrintActionSlotKey, defineAsyncComponent(loadCatalogPrintAction))\n",
    'src/app/boundary-validation.ts',
  )

  console.log(
    'Frontend boundary validation passed: 14 path bypasses, 13 entrypoint imports, and 4 dynamic-source bypasses rejected; 15 seams allowed.',
  )
} finally {
  await rm(generatedFixture, { force: true })
  await rmdir(dirname(generatedFixture)).catch(() => {})
}
