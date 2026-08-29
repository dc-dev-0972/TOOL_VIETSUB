export const PROJECT_OPERATION_TIMEOUT_MS = 45_000

export const PROJECT_HOST_UNAVAILABLE_MESSAGE =
  'Chức năng dự án chỉ hoạt động trong ứng dụng TOOL VIETSUB desktop.'

export const PROJECT_OPERATION_TIMEOUT_MESSAGE =
  'Không nhận được phản hồi hoàn tất từ ứng dụng. Trạng thái dự án đang được đồng bộ lại.'

type CancelScheduledCallback = () => void
type TimeoutScheduler = (
  callback: () => void,
  delayMilliseconds: number,
) => CancelScheduledCallback

const scheduleTimeout: TimeoutScheduler = (callback, delayMilliseconds) => {
  const handle = globalThis.setTimeout(callback, delayMilliseconds)
  return () => globalThis.clearTimeout(handle)
}

export class ProjectOperationWatchdog {
  private cancelScheduledCallback: CancelScheduledCallback | null = null
  private generation = 0

  constructor(
    private readonly timeoutMilliseconds = PROJECT_OPERATION_TIMEOUT_MS,
    private readonly schedule: TimeoutScheduler = scheduleTimeout,
  ) {}

  arm(onTimeout: () => void) {
    this.clear()
    const generation = this.generation
    this.cancelScheduledCallback = this.schedule(() => {
      if (generation !== this.generation) return
      this.cancelScheduledCallback = null
      onTimeout()
    }, this.timeoutMilliseconds)
  }

  clear() {
    this.generation += 1
    this.cancelScheduledCallback?.()
    this.cancelScheduledCallback = null
  }
}
