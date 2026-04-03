const ANALYSIS_TIMEOUT_MS = 1500
const MAX_WARNINGS = 3
const MAX_SAMPLE_WIDTH = 96
const CARD_ASPECT_RATIO_MIN = 0.69
const CARD_ASPECT_RATIO_MAX = 0.76
const TIGHT_CROP_ASPECT_RATIO = 0.78
const HIGHLIGHT_CLIPPING_THRESHOLD = 0.12
const DARK_IMAGE_MEAN_THRESHOLD = 72
const DARK_IMAGE_RATIO_THRESHOLD = 0.35

function roundAspectRatio(value) {
  return Math.round(value * 100) / 100
}

function dedupeWarnings(warnings) {
  return [...new Set(warnings)].slice(0, MAX_WARNINGS)
}

function unavailablePayload() {
  return {
    state: "analysis_unavailable",
    warnings: [],
    width: null,
    height: null,
    aspect_ratio: null,
  }
}

function createSampleCanvas(width, height) {
  const canvas = document.createElement("canvas")
  canvas.width = width
  canvas.height = height
  return canvas
}

function waitForImageLoad(image, timeoutMs) {
  return new Promise((resolve, reject) => {
    const timeoutId = window.setTimeout(() => {
      cleanup()
      reject(new Error("image-load-timeout"))
    }, timeoutMs)

    const cleanup = () => {
      window.clearTimeout(timeoutId)
      image.removeEventListener("load", handleLoad)
      image.removeEventListener("error", handleError)
    }

    const handleLoad = () => {
      cleanup()
      resolve(image)
    }

    const handleError = () => {
      cleanup()
      reject(new Error("image-load-failed"))
    }

    image.addEventListener("load", handleLoad, {once: true})
    image.addEventListener("error", handleError, {once: true})
  })
}

async function waitForDecodedImage(image, timeoutMs = ANALYSIS_TIMEOUT_MS) {
  if (!(image instanceof HTMLImageElement)) {
    throw new Error("missing-preview-image")
  }

  if (image.complete && image.naturalWidth > 0 && image.naturalHeight > 0) {
    return image
  }

  if (typeof image.decode === "function") {
    await Promise.race([
      image.decode(),
      new Promise((_, reject) => {
        window.setTimeout(() => reject(new Error("image-decode-timeout")), timeoutMs)
      }),
    ])
  } else {
    await waitForImageLoad(image, timeoutMs)
  }

  if (image.naturalWidth <= 0 || image.naturalHeight <= 0) {
    throw new Error("invalid-image-dimensions")
  }

  return image
}

function collectImageMetrics(image) {
  const width = image.naturalWidth
  const height = image.naturalHeight

  if (!Number.isFinite(width) || !Number.isFinite(height) || width <= 0 || height <= 0) {
    throw new Error("invalid-image-dimensions")
  }

  const sampleWidth = Math.max(1, Math.min(width, MAX_SAMPLE_WIDTH))
  const sampleHeight = Math.max(1, Math.round((height / width) * sampleWidth))
  const canvas = createSampleCanvas(sampleWidth, sampleHeight)
  const context = canvas.getContext("2d", {willReadFrequently: true})

  if (!context || typeof context.getImageData !== "function") {
    throw new Error("canvas-unavailable")
  }

  context.drawImage(image, 0, 0, sampleWidth, sampleHeight)

  let imageData

  try {
    imageData = context.getImageData(0, 0, sampleWidth, sampleHeight)
  } catch (_error) {
    throw new Error("canvas-readback-unavailable")
  }

  const {data} = imageData
  const pixels = data.length / 4

  if (!pixels) {
    throw new Error("empty-image-sample")
  }

  let brightnessTotal = 0
  let highlightPixels = 0
  let darkPixels = 0

  for (let index = 0; index < data.length; index += 4) {
    const red = data[index]
    const green = data[index + 1]
    const blue = data[index + 2]
    const brightness = red * 0.2126 + green * 0.7152 + blue * 0.0722

    brightnessTotal += brightness

    if (brightness >= 245) highlightPixels += 1
    if (brightness <= 45) darkPixels += 1
  }

  return {
    width,
    height,
    aspectRatio: width / height,
    meanBrightness: brightnessTotal / pixels,
    highlightClippingRatio: highlightPixels / pixels,
    darkPixelRatio: darkPixels / pixels,
  }
}

function classifyMetrics(metrics) {
  const warnings = []

  if (metrics.aspectRatio < CARD_ASPECT_RATIO_MIN || metrics.aspectRatio > CARD_ASPECT_RATIO_MAX) {
    warnings.push("aspect_mismatch")
  }

  if (metrics.aspectRatio > TIGHT_CROP_ASPECT_RATIO) {
    warnings.push("tight_crop")
  }

  if (metrics.meanBrightness <= DARK_IMAGE_MEAN_THRESHOLD ||
      metrics.darkPixelRatio >= DARK_IMAGE_RATIO_THRESHOLD) {
    warnings.push("dark_image")
  }

  if (metrics.highlightClippingRatio >= HIGHLIGHT_CLIPPING_THRESHOLD) {
    warnings.push("glare", "highlight_clipping")
  }

  const normalizedWarnings = dedupeWarnings(warnings)
  const state = normalizedWarnings.some((warning) => ["aspect_mismatch", "tight_crop"].includes(warning))
    ? "framing_risk"
    : normalizedWarnings.length > 0
      ? "quality_risk"
      : "ready"

  return {
    state,
    warnings: normalizedWarnings,
    width: metrics.width,
    height: metrics.height,
    aspect_ratio: roundAspectRatio(metrics.aspectRatio),
  }
}

export async function analyzeRecognitionPreview(image) {
  const decodedImage = await waitForDecodedImage(image)
  return classifyMetrics(collectImageMetrics(decodedImage))
}

function recognitionEntryKey(entry, preview) {
  const entryRef = entry?.dataset?.recognitionEntryRef || "staged"
  const previewSrc = preview?.currentSrc || preview?.src || "unavailable"

  return `${entryRef}:${previewSrc}`
}

function findCompletedRecognitionEntry(root) {
  return root.querySelector(
    "[data-recognition-entry-ref][data-recognition-entry-valid='true'][data-recognition-entry-done='true']",
  )
}

function findRecognitionPreview(entry) {
  return entry?.querySelector("[data-recognition-preview-container='true'] img") || null
}

const RecognitionCaptureCoach = {
  mounted() {
    this.analysisFrame = null
    this.activeRunId = 0
    this.lastReportedKey = null
    this.lastPayloadSignature = null
    this.isDestroyed = false
    this.scheduleRecognitionAnalysis()
  },

  updated() {
    this.scheduleRecognitionAnalysis()
  },

  destroyed() {
    this.isDestroyed = true
    this.activeRunId += 1

    if (this.analysisFrame) {
      window.cancelAnimationFrame(this.analysisFrame)
      this.analysisFrame = null
    }
  },

  scheduleRecognitionAnalysis() {
    if (this.analysisFrame) {
      window.cancelAnimationFrame(this.analysisFrame)
    }

    this.analysisFrame = window.requestAnimationFrame(() => {
      this.analysisFrame = null
      void this.analyzeStagedPreview()
    })
  },

  resetAnalysisTracking() {
    this.activeRunId += 1
    this.lastReportedKey = null
    this.lastPayloadSignature = null
  },

  pushRecognitionFeedback(key, payload) {
    const payloadSignature = JSON.stringify(payload)

    if (this.lastReportedKey === key && this.lastPayloadSignature === payloadSignature) {
      return
    }

    this.lastReportedKey = key
    this.lastPayloadSignature = payloadSignature
    this.pushEvent("recognition-capture-feedback", payload)
  },

  async analyzeStagedPreview() {
    if (this.isDestroyed) return

    if (this.el.dataset.recognitionUploadState !== "staged") {
      this.resetAnalysisTracking()
      return
    }

    const entry = findCompletedRecognitionEntry(this.el)

    if (!entry) {
      this.resetAnalysisTracking()
      return
    }

    const preview = findRecognitionPreview(entry)
    const entryKey = recognitionEntryKey(entry, preview)

    if (!preview) {
      this.pushRecognitionFeedback(`${entryKey}:missing-preview`, unavailablePayload())
      return
    }

    if (this.lastReportedKey === entryKey) {
      return
    }

    const runId = this.activeRunId + 1
    this.activeRunId = runId

    try {
      const payload = await analyzeRecognitionPreview(preview)

      if (this.isDestroyed || this.activeRunId !== runId) return

      this.pushRecognitionFeedback(entryKey, payload)
    } catch (_error) {
      if (this.isDestroyed || this.activeRunId !== runId) return

      this.pushRecognitionFeedback(`${entryKey}:analysis-unavailable`, unavailablePayload())
    }
  },
}

export default RecognitionCaptureCoach
