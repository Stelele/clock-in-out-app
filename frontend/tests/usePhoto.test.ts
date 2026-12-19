import { describe, expect, it, vi } from 'vitest'
import { usePhoto } from '@/composables/usePhoto'

const fakeVideo = () => ({
  videoWidth: 640,
  videoHeight: 480,
  muted: false,
  playsInline: false,
  srcObject: null as MediaStream | null,
  play: vi.fn().mockResolvedValue(undefined),
  pause: vi.fn(),
  addEventListener: vi.fn(),
  removeEventListener: vi.fn(),
}) as unknown as HTMLVideoElement & {
  play: ReturnType<typeof vi.fn>
  pause: ReturnType<typeof vi.fn>
}

const fakeCanvas = (blob: Blob | null) => {
  const drawImage = vi.fn()
  const canvas = {
    width: 0,
    height: 0,
    getContext: vi.fn().mockReturnValue({ drawImage }),
    toBlob: vi.fn((callback: BlobCallback) => callback(blob)),
  }
  return { canvas: canvas as unknown as HTMLCanvasElement, drawImage, canvasMock: canvas }
}

describe('usePhoto', () => {
  it('returns null when the camera permission is denied', async () => {
    const denied = Object.assign(new Error('Permission denied'), { name: 'NotAllowedError' })
    const getUserMedia = vi.fn().mockRejectedValue(denied)

    const photo = usePhoto({
      mediaDevices: { getUserMedia } as unknown as MediaDevices,
    })

    await expect(photo.capturePhoto()).resolves.toBeNull()
    expect(getUserMedia).toHaveBeenCalledWith({
      video: { facingMode: 'user' },
      audio: false,
    })
  })

  it('returns null when no camera API is available', async () => {
    const photo = usePhoto({ mediaDevices: null })
    await expect(photo.capturePhoto()).resolves.toBeNull()
  })

  it('returns null when the camera is unavailable', async () => {
    const notFound = Object.assign(new Error('No camera'), { name: 'NotFoundError' })
    const photo = usePhoto({
      mediaDevices: { getUserMedia: vi.fn().mockRejectedValue(notFound) } as unknown as MediaDevices,
    })

    await expect(photo.capturePhoto()).resolves.toBeNull()
  })

  it('captures a front-camera jpeg blob and stops the stream', async () => {
    const stop = vi.fn()
    const stream = {
      getTracks: () => [{ stop }],
    } as unknown as MediaStream
    const getUserMedia = vi.fn().mockResolvedValue(stream)
    const video = fakeVideo()
    const blob = new Blob(['jpeg'], { type: 'image/jpeg' })
    const { canvas, drawImage, canvasMock } = fakeCanvas(blob)

    const photo = usePhoto({
      mediaDevices: { getUserMedia } as unknown as MediaDevices,
      createVideoElement: () => video,
      createCanvas: () => canvas,
    })

    await expect(photo.capturePhoto()).resolves.toBe(blob)
    expect(getUserMedia).toHaveBeenCalledWith({
      video: { facingMode: 'user' },
      audio: false,
    })
    expect(drawImage).toHaveBeenCalledWith(video, 0, 0, 640, 480)
    expect(canvasMock.width).toBe(640)
    expect(canvasMock.height).toBe(480)
    expect(canvasMock.toBlob).toHaveBeenCalledWith(expect.any(Function), 'image/jpeg', 0.85)
    expect(stop).toHaveBeenCalledTimes(1)
  })

  it('returns null and stops the stream when encoding yields no blob', async () => {
    const stop = vi.fn()
    const stream = {
      getTracks: () => [{ stop }],
    } as unknown as MediaStream
    const video = fakeVideo()
    const { canvas } = fakeCanvas(null)

    const photo = usePhoto({
      mediaDevices: { getUserMedia: vi.fn().mockResolvedValue(stream) } as unknown as MediaDevices,
      createVideoElement: () => video,
      createCanvas: () => canvas,
    })

    await expect(photo.capturePhoto()).resolves.toBeNull()
    expect(stop).toHaveBeenCalledTimes(1)
  })

  it('stops a late-resolved stream after the camera request times out', async () => {
    vi.useFakeTimers()
    try {
      let resolveStream: (stream: MediaStream) => void = () => {}
      const pending = new Promise<MediaStream>((resolve) => {
        resolveStream = resolve
      })
      const stop = vi.fn()
      const stream = { getTracks: () => [{ stop }] } as unknown as MediaStream
      const photo = usePhoto({
        mediaDevices: { getUserMedia: vi.fn().mockReturnValue(pending) } as unknown as MediaDevices,
        timeoutMs: 50,
      })

      const capture = photo.capturePhoto()
      vi.advanceTimersByTime(50)
      await expect(capture).resolves.toBeNull()
      expect(stop).not.toHaveBeenCalled()

      resolveStream(stream)
      for (let i = 0; i < 5; i += 1) {
        await Promise.resolve()
      }
      expect(stop).toHaveBeenCalledTimes(1)
    } finally {
      vi.useRealTimers()
    }
  })
})
