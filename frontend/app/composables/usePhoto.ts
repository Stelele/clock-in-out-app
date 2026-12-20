export interface UsePhotoOptions {
  mediaDevices?: Pick<MediaDevices, 'getUserMedia'> | null
  createVideoElement?: () => HTMLVideoElement
  createCanvas?: () => HTMLCanvasElement
  timeoutMs?: number
  mimeType?: string
  quality?: number
}

export interface UsePhotoReturn {
  capturePhoto: () => Promise<Blob | null>
}

const DEFAULT_TIMEOUT_MS = 10_000
const DEFAULT_MIME_TYPE = 'image/jpeg'
const DEFAULT_QUALITY = 0.85

const withTimeout = <T>(promise: Promise<T>, timeoutMs: number): Promise<T> => {
  if (timeoutMs <= 0) {
    return promise
  }
  return new Promise<T>((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('Camera request timed out')), timeoutMs)
    promise.then(
      (value) => {
        clearTimeout(timer)
        resolve(value)
      },
      (error: unknown) => {
        clearTimeout(timer)
        reject(error)
      },
    )
  })
}

const acquireStream = (
  mediaDevices: Pick<MediaDevices, 'getUserMedia'>,
  timeoutMs: number,
): Promise<MediaStream> => {
  const request = mediaDevices.getUserMedia({ video: { facingMode: 'user' }, audio: false })
  return new Promise<MediaStream>((resolve, reject) => {
    let settled = false
    const timer = timeoutMs > 0
      ? setTimeout(() => {
          settled = true
          reject(new Error('Camera request timed out'))
        }, timeoutMs)
      : null

    request.then(
      (stream) => {
        if (settled) {
          // Permission was granted after we timed out; release the camera immediately.
          for (const track of stream.getTracks()) {
            track.stop()
          }
          return
        }
        settled = true
        if (timer !== null) {
          clearTimeout(timer)
        }
        resolve(stream)
      },
      (error: unknown) => {
        if (settled) {
          return
        }
        settled = true
        if (timer !== null) {
          clearTimeout(timer)
        }
        reject(error)
      },
    )
  })
}

const waitForVideoReady = (video: HTMLVideoElement, timeoutMs: number): Promise<void> => {
  if (video.videoWidth > 0 && video.videoHeight > 0) {
    return Promise.resolve()
  }
  return withTimeout(
    new Promise<void>((resolve, reject) => {
      const cleanup = (): void => {
        video.removeEventListener('loadedmetadata', handleReady)
        video.removeEventListener('error', handleError)
      }
      const handleReady = (): void => {
        cleanup()
        resolve()
      }
      const handleError = (): void => {
        cleanup()
        reject(new Error('Camera stream error'))
      }
      video.addEventListener('loadedmetadata', handleReady, { once: true })
      video.addEventListener('error', handleError, { once: true })
    }),
    timeoutMs,
  )
}

export const usePhoto = (options: UsePhotoOptions = {}): UsePhotoReturn => {
  const timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS
  const mimeType = options.mimeType ?? DEFAULT_MIME_TYPE
  const quality = options.quality ?? DEFAULT_QUALITY
  const createVideoElement = options.createVideoElement ?? (() => document.createElement('video'))
  const createCanvas = options.createCanvas ?? (() => document.createElement('canvas'))

  const resolveMediaDevices = (): Pick<MediaDevices, 'getUserMedia'> | null => {
    if (options.mediaDevices !== undefined) {
      return options.mediaDevices
    }
    if (typeof navigator === 'undefined' || navigator.mediaDevices === undefined) {
      return null
    }
    return navigator.mediaDevices
  }

  const capturePhoto = async (): Promise<Blob | null> => {
    const mediaDevices = resolveMediaDevices()
    if (mediaDevices === null || typeof mediaDevices.getUserMedia !== 'function') {
      return null
    }

    let stream: MediaStream | null = null
    let video: HTMLVideoElement | null = null
    try {
      stream = await acquireStream(mediaDevices, timeoutMs)

      video = createVideoElement()
      video.muted = true
      video.playsInline = true
      video.srcObject = stream
      try {
        await video.play()
      } catch {
        // Autoplay policies can reject play(); a frame may still be available.
      }
      await waitForVideoReady(video, timeoutMs)

      const width = video.videoWidth
      const height = video.videoHeight
      if (width <= 0 || height <= 0) {
        return null
      }

      const canvas = createCanvas()
      canvas.width = width
      canvas.height = height
      const context = canvas.getContext('2d')
      if (context === null) {
        return null
      }
      context.drawImage(video, 0, 0, width, height)

      return await new Promise<Blob | null>((resolve) => {
        canvas.toBlob((result) => resolve(result), mimeType, quality)
      })
    } catch {
      return null
    } finally {
      if (video !== null) {
        video.pause()
        video.srcObject = null
      }
      for (const track of stream?.getTracks() ?? []) {
        track.stop()
      }
    }
  }

  return { capturePhoto }
}
