import { describe, expect, it, vi } from 'vitest'
import { ProjectOperationWatchdog } from './projectOperation'

describe('ProjectOperationWatchdog', () => {
  it('runs the timeout callback after the configured delay', () => {
    let scheduled: (() => void) | null = null
    let delay = 0
    const watchdog = new ProjectOperationWatchdog(1234, (callback, milliseconds) => {
      scheduled = callback
      delay = milliseconds
      return () => { scheduled = null }
    })
    const onTimeout = vi.fn()

    watchdog.arm(onTimeout)
    expect(delay).toBe(1234)
    expect(scheduled).not.toBeNull()
    ;(scheduled as unknown as () => void)()

    expect(onTimeout).toHaveBeenCalledOnce()
  })

  it('cancels a pending timeout when the native operation completes', () => {
    let scheduled: (() => void) | null = null
    const watchdog = new ProjectOperationWatchdog(1000, (callback) => {
      scheduled = callback
      return () => { scheduled = null }
    })
    const onTimeout = vi.fn()

    watchdog.arm(onTimeout)
    watchdog.clear()

    expect(scheduled).toBeNull()
    expect(onTimeout).not.toHaveBeenCalled()
  })

  it('replaces the previous timeout when a new operation starts', () => {
    const scheduled: Array<{ callback: () => void, cancelled: boolean }> = []
    const watchdog = new ProjectOperationWatchdog(1000, (callback) => {
      const entry = { callback, cancelled: false }
      scheduled.push(entry)
      return () => { entry.cancelled = true }
    })
    const firstTimeout = vi.fn()
    const secondTimeout = vi.fn()

    watchdog.arm(firstTimeout)
    watchdog.arm(secondTimeout)
    scheduled[0].callback()
    scheduled[1].callback()

    expect(scheduled[0].cancelled).toBe(true)
    expect(firstTimeout).not.toHaveBeenCalled()
    expect(secondTimeout).toHaveBeenCalledOnce()
  })
})
