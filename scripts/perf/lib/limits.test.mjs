import assert from 'node:assert/strict'
import { describe, it } from 'node:test'

import { containerLimits, limitProblems, TWO_CPUS, TWO_GIB } from './limits.mjs'

describe('container limits', () => {
  it('reads each container\'s HostConfig limits and keeps an inspect failure as an error', () => {
    const inspected = []
    const inspect = (id) => {
      inspected.push(id)
      return id === 'bad'
        ? { status: 1, stdout: '', stderr: 'Error: No such object: bad\n' }
        : { status: 0, stdout: JSON.stringify({ NanoCpus: TWO_CPUS, Memory: TWO_GIB, MemorySwap: TWO_GIB, PidsLimit: 256 }), stderr: '' }
    }
    assert.deepEqual(
      containerLimits(
        [
          ['web', 'w1'],
          ['db', 'bad'],
        ],
        { inspect },
      ),
      [
        { name: 'web', nanoCpus: TWO_CPUS, cpus: 2, memoryBytes: TWO_GIB, memorySwapBytes: TWO_GIB, pidsLimit: 256 },
        { name: 'db', error: 'Error: No such object: bad' },
      ],
    )
    assert.deepEqual(inspected, ['w1', 'bad'])
  })

  it('requires 2 CPUs and 2 GiB without extra swap on every container', () => {
    assert.deepEqual(limitProblems([{ name: 'web', nanoCpus: TWO_CPUS, memoryBytes: TWO_GIB, memorySwapBytes: TWO_GIB }]), [])
    assert.deepEqual(limitProblems([{ name: 'db', nanoCpus: 0, memoryBytes: 0, memorySwapBytes: 0 }]), [
      `db has NanoCpus 0, expected ${String(TWO_CPUS)}`,
      `db has Memory 0, expected ${String(TWO_GIB)}`,
      `db has MemorySwap 0, expected ${String(TWO_GIB)}`,
    ])
    assert.deepEqual(limitProblems([{ name: 'web', nanoCpus: TWO_CPUS, memoryBytes: TWO_GIB, memorySwapBytes: -1 }]), [`web has MemorySwap -1, expected ${String(TWO_GIB)}`])
    assert.deepEqual(limitProblems([{ name: 'db', error: 'gone' }]), ['db: gone'])
  })
})
