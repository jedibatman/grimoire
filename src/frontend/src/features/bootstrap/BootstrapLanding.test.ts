import { render, screen } from '@testing-library/vue'
import { describe, expect, it } from 'vitest'

import { BootstrapLanding } from './index'

describe('BootstrapLanding', () => {
  it('identifies the replacement workspace without claiming product migration', () => {
    render(BootstrapLanding)

    expect(
      screen.getByRole('heading', {
        level: 1,
        name: 'Grimoire Rewrite Workspace',
      }),
    ).toBeTruthy()
    expect(screen.getByRole('status').textContent).toContain('separate from the frozen Phoenix')
  })
})
