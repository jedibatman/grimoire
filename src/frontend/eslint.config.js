import { fileURLToPath } from 'node:url'

import eslint from '@eslint/js'
import boundaries from 'eslint-plugin-boundaries'
import vue from 'eslint-plugin-vue'
import globals from 'globals'
import tseslint from 'typescript-eslint'

const frontendRoot = fileURLToPath(new URL('.', import.meta.url))
const appTypeScriptConfig = fileURLToPath(new URL('./tsconfig.app.json', import.meta.url))
const dynamicImportSourceMessage =
  'Dynamic import sources must be ordinary string literals so architecture boundaries remain analyzable.'
const collectionEntrypointMessage =
  'The collection, deck, analytics, playtest, and glossary entrypoints are initial JavaScript: use only `import type` and `import()` here, never a static value import or re-export.'

export default tseslint.config(
  {
    ignores: ['dist/**', 'coverage/**'],
  },
  eslint.configs.recommended,
  ...tseslint.configs.strict,
  ...vue.configs['flat/recommended'],
  {
    files: ['**/*.{ts,vue}'],
    languageOptions: {
      globals: {
        ...globals.browser,
      },
      parserOptions: {
        parser: tseslint.parser,
      },
    },
    rules: {
      'vue/block-order': ['error', { order: ['script', 'template', 'style'] }],
    },
  },
  {
    files: ['src/**/*.{ts,vue}'],
    plugins: {
      boundaries,
    },
    settings: {
      'boundaries/root-path': frontendRoot,
      'boundaries/include': ['src/**/*.{ts,vue}'],
      'boundaries/elements': [
        {
          type: 'generated-api',
          pattern: 'src/api/generated',
          partialMatch: false,
        },
        {
          type: 'feature',
          pattern: 'src/features/*',
          capture: ['featureName'],
          partialMatch: false,
        },
        { type: 'api', pattern: 'src/api', partialMatch: false },
        { type: 'app', pattern: 'src/app', partialMatch: false },
        { type: 'shared', pattern: 'src/shared', partialMatch: false },
        { type: 'entry', pattern: 'src', partialMatch: false },
      ],
      'boundaries/dependency-nodes': ['import', 'export', 'dynamic-import'],
      'boundaries/legacy-templates': false,
      'boundaries/legacy-warnings': false,
      'import/resolver': {
        typescript: {
          project: appTypeScriptConfig,
        },
      },
    },
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'ImportExpression[source.type!="Literal"]',
          message: dynamicImportSourceMessage,
        },
      ],
      'no-restricted-imports': [
        'error',
        {
          paths: [
            {
              name: 'openapi-fetch',
              message: 'Call the API through src/api/index.ts, the app-owned adapter.',
            },
          ],
        },
      ],
      'boundaries/no-unknown-files': 'error',
      'boundaries/no-unknown-dependencies': 'error',
      'boundaries/dependencies': [
        'error',
        {
          default: 'allow',
          policies: [
            {
              to: { element: { type: 'feature' } },
              disallow: { to: { element: { type: 'feature' } } },
              message: 'Import features through their public index.ts entrypoint.',
            },
            {
              to: { element: { type: 'feature', fileInternalPath: 'index.ts' } },
              allow: {
                to: { element: { type: 'feature', fileInternalPath: 'index.ts' } },
              },
            },
            {
              from: { element: { type: 'feature' } },
              to: { element: { type: 'feature' } },
              disallow: { to: { element: { type: 'feature' } } },
              message:
                'Feature modules cannot import another feature; compose features in the app layer.',
            },
            {
              to: { element: { type: 'api' } },
              disallow: { to: { element: { type: 'api' } } },
              message: 'Import API adapters through src/api/index.ts.',
            },
            {
              to: { element: { type: 'api', fileInternalPath: 'index.ts' } },
              allow: {
                to: { element: { type: 'api', fileInternalPath: 'index.ts' } },
              },
            },
            {
              to: { element: { type: 'generated-api' } },
              disallow: { to: { element: { type: 'generated-api' } } },
              message: 'Generated transport code must stay behind the app-owned API adapter.',
            },
            {
              from: { element: { type: 'api' } },
              to: { element: { type: 'generated-api' } },
              allow: { to: { element: { type: 'generated-api' } } },
            },
          ],
        },
      ],
    },
  },
  {
    // The app router imports this entrypoint statically, so whatever it imports by value would be
    // initial. Flat config replaces the `src/**` options for this rule, so the dynamic-import
    // selector is repeated.
    files: [
      'src/features/collection/index.ts',
      'src/features/decks/index.ts',
      'src/features/analytics/index.ts',
      'src/features/playtest/index.ts',
      'src/features/glossary/index.ts',
    ],
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'ImportExpression[source.type!="Literal"]',
          message: dynamicImportSourceMessage,
        },
        {
          selector: 'ImportDeclaration[importKind!="type"]',
          message: collectionEntrypointMessage,
        },
        {
          selector: 'ExportNamedDeclaration[source]',
          message: collectionEntrypointMessage,
        },
        {
          selector: 'ExportAllDeclaration',
          message: collectionEntrypointMessage,
        },
      ],
    },
  },
  {
    files: [
      'eslint.config.js',
      'vite.config.ts',
      'playwright.config.ts',
      'scripts/**/*.mjs',
      'e2e/**/*.ts',
    ],
    languageOptions: {
      globals: {
        ...globals.node,
      },
    },
  },
  {
    // The adapter is the one place allowed to own the HTTP client.
    files: ['src/api/**/*.ts'],
    rules: {
      'no-restricted-imports': 'off',
    },
  },
)
