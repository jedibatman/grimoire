import assert from 'node:assert/strict'
import { mkdir, rm, rmdir, writeFile } from 'node:fs/promises'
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
  await expectBoundaryViolation(
    'admin adapter bypass of the API entrypoint',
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

  console.log(
    'Frontend boundary validation passed: 9 path bypasses and 3 dynamic-source bypasses rejected; 3 seams allowed.',
  )
} finally {
  await rm(generatedFixture, { force: true })
  await rmdir(dirname(generatedFixture)).catch(() => {})
}
