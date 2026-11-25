/** The device class a product event reports, from the viewport width in CSS pixels. */
export type DeviceClass = 'mobile' | 'tablet' | 'desktop' | 'unknown'

/** Below 640 is mobile, below 1024 tablet, otherwise desktop; no usable width is unknown. */
export function classifyDevice(width: number | null | undefined): DeviceClass {
  if (width === null || width === undefined || !Number.isFinite(width) || width <= 0) {
    return 'unknown'
  }
  if (width < 640) {
    return 'mobile'
  }
  return width < 1024 ? 'tablet' : 'desktop'
}

/** The current viewport's device class. */
export function currentDeviceClass(): DeviceClass {
  return classifyDevice(globalThis.innerWidth || document.documentElement.clientWidth)
}
