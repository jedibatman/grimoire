import { afterEach, describe, expect, it } from 'vitest'

import { bottomBarBlockSize, setBottomBarBlockSize } from './bottomBar'

const property = '--bottom-bar-block-size'

afterEach(() => {
  setBottomBarBlockSize(null)
})

describe('bottom bar block size', () => {
  it('is null, with no property on the root element, until a bar is measured', () => {
    expect(bottomBarBlockSize.value).toBeNull()
    expect(document.documentElement.style.getPropertyValue(property)).toBe('')
  })

  it('mirrors a number to the root element in pixels, and to the ref', () => {
    setBottomBarBlockSize(57)

    expect(bottomBarBlockSize.value).toBe(57)
    expect(document.documentElement.style.getPropertyValue(property)).toBe('57px')

    setBottomBarBlockSize(80)
    expect(bottomBarBlockSize.value).toBe(80)
    expect(document.documentElement.style.getPropertyValue(property)).toBe('80px')
  })

  it('removes the property for null', () => {
    setBottomBarBlockSize(57)

    setBottomBarBlockSize(null)

    expect(bottomBarBlockSize.value).toBeNull()
    expect(document.documentElement.style.getPropertyValue(property)).toBe('')
  })
})
