import { act, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { VoiceRecorder } from './VoiceRecorder'

class RecorderFixture {
  static current: RecorderFixture | null = null
  static isTypeSupported(type: string) {
    return type.startsWith('audio/webm')
  }
  state: RecordingState = 'inactive'
  mimeType = 'audio/webm;codecs=opus'
  ondataavailable: ((event: { data: Blob }) => void) | null = null
  onstop: (() => void) | null = null
  onerror: (() => void) | null = null
  constructor() {
    RecorderFixture.current = this
  }
  start() {
    this.state = 'recording'
  }
  pause() {
    this.state = 'paused'
  }
  resume() {
    this.state = 'recording'
  }
  stop() {
    this.state = 'inactive'
    this.ondataavailable?.({
      data: new Blob(['synthetic-browser-audio-bytes'], { type: this.mimeType }),
    })
    this.onstop?.()
  }
}

function installMicrophone() {
  const stop = vi.fn()
  const getUserMedia = vi.fn().mockResolvedValue({ getTracks: () => [{ stop }] })
  vi.stubGlobal('MediaRecorder', RecorderFixture)
  vi.stubGlobal('navigator', { mediaDevices: { getUserMedia } })
  vi.stubGlobal('URL', {
    createObjectURL: vi.fn(() => 'blob:synthetic-preview'),
    revokeObjectURL: vi.fn(),
  })
  return { stop, getUserMedia }
}

afterEach(() => {
  vi.unstubAllGlobals()
  RecorderFixture.current = null
})

describe('consented private recording', () => {
  it('requires explicit consent, supports pause/resume, and returns reviewable audio only after stop', async () => {
    const { stop, getUserMedia } = installMicrophone()
    const recorded = vi.fn()
    const { unmount } = render(<VoiceRecorder onRecorded={recorded} />)
    expect(screen.getByRole('button', { name: 'Start recording' })).toBeDisabled()
    expect(getUserMedia).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('checkbox'))
    fireEvent.click(screen.getByRole('button', { name: 'Start recording' }))
    await screen.findByRole('button', { name: 'Pause recording' })
    expect(recorded).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Pause recording' }))
    expect(RecorderFixture.current?.state).toBe('paused')
    fireEvent.click(screen.getByRole('button', { name: 'Resume recording' }))
    expect(RecorderFixture.current?.state).toBe('recording')
    fireEvent.click(screen.getByRole('button', { name: 'Stop & review recording' }))
    expect(recorded).toHaveBeenCalledOnce()
    expect(recorded.mock.calls[0]?.[0]).toBeInstanceOf(File)
    expect(screen.getByLabelText('Private voice note preview')).toHaveAttribute(
      'src',
      'blob:synthetic-preview',
    )
    expect(screen.getByRole('status')).toHaveTextContent('not uploaded')
    expect(stop).toHaveBeenCalledOnce()
    unmount()
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:synthetic-preview')
  })

  it('makes permission denial actionable without inventing a transcript', async () => {
    const { getUserMedia } = installMicrophone()
    getUserMedia.mockRejectedValue(new DOMException('Denied', 'NotAllowedError'))
    const recorded = vi.fn()
    render(<VoiceRecorder onRecorded={recorded} />)
    fireEvent.click(screen.getByRole('checkbox'))
    fireEvent.click(screen.getByRole('button', { name: 'Start recording' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('permission was denied')
    expect(recorded).not.toHaveBeenCalled()
    expect(screen.queryByLabelText('Private voice note preview')).not.toBeInTheDocument()
  })

  it('releases a microphone permission result arriving after the component unmounts', async () => {
    const { stop, getUserMedia } = installMicrophone()
    let resolve: ((value: { getTracks: () => { stop: typeof stop }[] }) => void) | undefined
    getUserMedia.mockReturnValue(
      new Promise((complete) => {
        resolve = complete
      }),
    )
    const recorded = vi.fn()
    const { unmount } = render(<VoiceRecorder onRecorded={recorded} />)
    fireEvent.click(screen.getByRole('checkbox'))
    fireEvent.click(screen.getByRole('button', { name: 'Start recording' }))
    unmount()
    await act(async () => resolve?.({ getTracks: () => [{ stop }] }))
    expect(stop).toHaveBeenCalledOnce()
    expect(recorded).not.toHaveBeenCalled()
  })

  it('stops capturing on navigation without uploading or retaining an abandoned recording', async () => {
    const { stop } = installMicrophone()
    const recorded = vi.fn()
    const { unmount } = render(<VoiceRecorder onRecorded={recorded} />)
    fireEvent.click(screen.getByRole('checkbox'))
    fireEvent.click(screen.getByRole('button', { name: 'Start recording' }))
    await screen.findByRole('button', { name: 'Stop & review recording' })
    unmount()
    expect(stop).toHaveBeenCalledOnce()
    expect(recorded).not.toHaveBeenCalled()
  })
})
