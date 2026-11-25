import { afterEach, describe, expect, it } from 'vitest'

import { classifyDevice, currentDeviceClass } from './deviceClass'

const initialWidth = window.innerWidth

afterEach(() => {
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: initialWidth })
})

describe('device class', () => {
  it.each([
    [1, 'mobile'],
    [639, 'mobile'],
    [640, 'tablet'],
    [700, 'tablet'],
    [1023, 'tablet'],
    [1024, 'desktop'],
    [2560, 'desktop'],
  ] as const)('classifies %s CSS pixels as %s', (width, expected) => {
    expect(classifyDevice(width)).toBe(expected)
  })

  it.each([undefined, null, 0, -1, Number.NaN, Number.POSITIVE_INFINITY])('is unknown with no usable width (%s)', (width) => {
    expect(classifyDevice(width)).toBe('unknown')
  })

  it('reads the current viewport width', () => {
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 500 })
    expect(currentDeviceClass()).toBe('mobile')
    Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: 1280 })
    expect(currentDeviceClass()).toBe('desktop')
  })
})
