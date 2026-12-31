import { useEffect, useRef } from 'react'
import { Download, FolderOpen, TriangleAlert, X } from 'lucide-react'
import { formatBytes } from '../lib/format'
import type { FfmpegInstallProgress, FfmpegRuntimeStatus } from '../types'

type FfmpegSetupDialogProps = {
  open: boolean
  status: FfmpegRuntimeStatus
  progress: FfmpegInstallProgress | null
  error: string | null
  pendingFileName: string | null
  force: boolean
  onInstall: () => void
  onSelectFolder: () => void
  onCancel: () => void
}

function getProgressStatusLabel(phase: FfmpegInstallProgress['phase']): string {
  switch (phase) {
    case 'DOWNLOAD':
      return 'Đang tải...'
    case 'VERIFY':
      return 'Đang kiểm tra...'
    case 'EXTRACT':
      return 'Đang giải nén...'
    case 'INSTALL':
      return 'Đang cài đặt...'
    case 'READY':
      return 'Hoàn tất'
  }
}

function formatDownloadRatio(bytesProcessed: number, totalBytes: number): string {
  const safeTotal = Math.max(0, totalBytes)
  const safeProcessed = safeTotal > 0
    ? Math.min(Math.max(0, bytesProcessed), safeTotal)
    : Math.max(0, bytesProcessed)
  const processedMb = safeProcessed / 1024 / 1024
  const totalMb = safeTotal / 1024 / 1024
  const processedLabel = processedMb <= 0 ? '0' : processedMb.toFixed(processedMb >= 100 ? 0 : 1)
  const totalLabel = totalMb <= 0 ? '0' : totalMb.toFixed(totalMb >= 100 ? 0 : 1)
  return `${processedLabel} / ${totalLabel} MB`
}

export function FfmpegSetupDialog({
  open,
  status,
  progress,
  error,
  force,
  onInstall,
  onSelectFolder,
  onCancel,
}: FfmpegSetupDialogProps) {
  const installRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!open || progress) return
    window.setTimeout(() => installRef.current?.focus(), 0)
  }, [open, progress])

  if (!open) return null

  const busy = progress !== null && progress.phase !== 'READY'
  const title = force
    ? status.version && status.version !== status.targetVersion ? 'Cập nhật FFmpeg' : 'Cài lại FFmpeg'
    : 'Cài đặt FFmpeg'
  const clampedPercent = progress ? Math.min(100, Math.max(0, Math.round(progress.percent))) : 0
  const sizeSummary = progress?.phase === 'DOWNLOAD' && progress.totalBytes > 0
    ? formatDownloadRatio(progress.bytesProcessed, progress.totalBytes)
    : formatBytes(status.downloadBytes)

  return (
    <div className="ffmpeg-dialog-backdrop" role="presentation">
      <section className="ffmpeg-dialog" role="dialog" aria-modal="true" aria-labelledby="ffmpeg-dialog-title">
        <header>
          <div className="ffmpeg-dialog__mark" aria-hidden="true">
            <Download size={17} strokeWidth={2} />
          </div>
          <h2 id="ffmpeg-dialog-title">{title}</h2>
          <button type="button" className="ffmpeg-dialog__close" aria-label="Đóng" onClick={onCancel}>
            <X size={16} />
          </button>
        </header>

        <div className="ffmpeg-dialog__body">
          <div className="ffmpeg-status-card" aria-live={progress ? 'polite' : undefined}>
            <div className="ffmpeg-status-card__top">
              <strong>FFmpeg {status.targetVersion}</strong>
              {progress ? (
                <span className="ffmpeg-status-card__percent">{clampedPercent}%</span>
              ) : (
                <span className="ffmpeg-status-card__size">{formatBytes(status.downloadBytes)}</span>
              )}
            </div>

            {progress ? (
              <>
                <div
                  className="ffmpeg-progress__track"
                  role="progressbar"
                  aria-valuemin={0}
                  aria-valuemax={100}
                  aria-valuenow={clampedPercent}
                >
                  <span style={{ width: `${clampedPercent}%` }} />
                </div>

                <div className="ffmpeg-status-card__meta">
                  <span>{getProgressStatusLabel(progress.phase)}</span>
                  <span className="ffmpeg-status-card__ratio">{sizeSummary}</span>
                </div>
              </>
            ) : null}
          </div>

          {error ? (
            <div className="ffmpeg-dialog__error" role="alert">
              <TriangleAlert size={15} />
              <span>{error}</span>
            </div>
          ) : null}
        </div>

        <footer>
          <button
            type="button"
            className="ffmpeg-dialog__folder-btn"
            onClick={onSelectFolder}
            disabled={busy}
          >
            <FolderOpen size={14} />
            <span>Chọn bản đã có</span>
          </button>

          <div className="ffmpeg-dialog__actions">
            <button type="button" className="secondary" onClick={onCancel}>
              {busy ? 'Hủy tải' : 'Hủy'}
            </button>
            {!busy ? (
              <button ref={installRef} type="button" className="primary" onClick={onInstall}>
                <Download size={14} />
                <span>{error ? 'Thử lại' : force ? 'Tiếp tục' : 'Tải xuống'}</span>
              </button>
            ) : null}
          </div>
        </footer>
      </section>
    </div>
  )
}
