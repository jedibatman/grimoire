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
const entrypointMessage =
  'Feature entrypoints (src/features/*/index.ts) are initial JavaScript: use only `import type`, `import()` loaders, and static value imports from the allowlist in eslint.config.js, never another static value import or re-export.'
/**
 * Modules a feature entrypoint may import by value, because the app already loads them initially.
 * Widening this list is a reviewed edit: src/app/features.test.ts fails when a listed module is
 * not statically reachable from src/main.ts.
 */
const entrypointValueImports = ['@/api', '@/shared/linkTokenHolder']
const entrypointValueImportSelector = `ImportDeclaration[importKind!="type"]${entrypointValueImports
  .map((module) => `:not([source.value="${module}"])`)
  .join('')}`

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
              message: 'Call the API through an app-owned adapter: `@/api` or `@/api/<module>`.',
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
            // Any adapter module is public (`@/api` or `@/api/<module>`); the transport client and
            // the adapter tests are not.
            {
              to: { element: { type: 'api', fileInternalPath: ['client.ts', '**/*.test.ts'] } },
              disallow: {
                to: { element: { type: 'api', fileInternalPath: ['client.ts', '**/*.test.ts'] } },
              },
              message: 'Import API adapters as `@/api` or `@/api/<module>`; the transport client stays private.',
            },
            {
              from: { element: { type: 'api' } },
              to: { element: { type: 'api' } },
              allow: { to: { element: { type: 'api' } } },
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
    // The app layer collects every feature entrypoint statically, so whatever one imports by value
    // is initial. Flat config replaces the `src/**` options for this rule, so the dynamic-import
    // selector is repeated.
    files: ['src/features/*/index.ts'],
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'ImportExpression[source.type!="Literal"]',
          message: dynamicImportSourceMessage,
        },
        {
          selector: entrypointValueImportSelector,
          message: entrypointMessage,
        },
        {
          selector: 'ExportNamedDeclaration[source]',
          message: entrypointMessage,
        },
        {
          selector: 'ExportAllDeclaration',
          message: entrypointMessage,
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
