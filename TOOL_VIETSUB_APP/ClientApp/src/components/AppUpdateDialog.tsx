import { AlertTriangle, CheckCircle2, Download, RefreshCw, Rocket, ShieldCheck, X } from 'lucide-react'
import type { AppUpdateState } from '../types'

type AppUpdateDialogProps = {
  open: boolean
  state: AppUpdateState
  onClose: () => void
  onCheck: () => void
  onDownload: () => void
  onCancel: () => void
  onInstall: () => void
}

function formatBytes(value: number) {
  if (value <= 0) return '0 MB'
  return `${(value / 1024 / 1024).toFixed(value >= 100 * 1024 * 1024 ? 0 : 1)} MB`
}

export function AppUpdateDialog({
  open,
  state,
  onClose,
  onCheck,
  onDownload,
  onCancel,
  onInstall,
}: AppUpdateDialogProps) {
  if (!open) return null

  const busy = state.status === 'checking' || state.status === 'downloading' || state.status === 'installing'
  const title = state.status === 'ready'
    ? 'Sẵn sàng cài đặt'
    : state.updateAvailable
      ? `TOOL VIETSUB ${state.latestVersion}`
      : 'Cập nhật TOOL VIETSUB'

  return (
    <div
      className="app-update-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !state.mandatory && !busy) onClose()
      }}
    >
      <section
        className={`app-update-dialog${state.mandatory ? ' app-update-dialog--mandatory' : ''}`}
        role="dialog"
        aria-modal="true"
        aria-labelledby="app-update-title"
      >
        <header className="app-update-dialog__header">
          <span className="app-update-dialog__icon"><Rocket size={24} /></span>
          <div>
            <span className="app-update-dialog__eyebrow">
              <ShieldCheck size={14} /> Cập nhật đã xác minh
            </span>
            <h2 id="app-update-title">{title}</h2>
            <p>Phiên bản hiện tại: {state.currentVersion}</p>
          </div>
          {!state.mandatory && !busy ? (
            <button type="button" className="app-update-dialog__close" aria-label="Đóng" onClick={onClose}>
              <X size={18} />
            </button>
          ) : null}
        </header>

        <div className="app-update-dialog__body">
          <div className={`app-update-dialog__status app-update-dialog__status--${state.status}`}>
            {state.status === 'error' ? <AlertTriangle size={19} /> : <CheckCircle2 size={19} />}
            <span>{state.message}</span>
          </div>

          {state.status === 'downloading' ? (
            <div className="app-update-progress" aria-label={`Đã tải ${state.progressPercent}%`}>
              <div className="app-update-progress__meta">
                <span>{formatBytes(state.bytesDownloaded)} / {formatBytes(state.totalBytes)}</span>
                <strong>{state.progressPercent}%</strong>
              </div>
              <div className="app-update-progress__track">
                <span style={{ width: `${state.progressPercent}%` }} />
              </div>
            </div>
          ) : null}

          {state.releaseNotes ? (
            <div className="app-update-notes">
              <strong>Nội dung phiên bản</strong>
              <p>{state.releaseNotes}</p>
            </div>
          ) : null}

          <div className="app-update-safety">
            <ShieldCheck size={17} />
            <p>Bộ cài chỉ được chạy sau khi chữ ký manifest và mã SHA-256 khớp với bản phát hành.</p>
          </div>
        </div>

        <footer className="app-update-dialog__footer">
          {state.mandatory ? <span>Bản này là cập nhật bắt buộc.</span> : <span>Dữ liệu dự án của bạn được giữ nguyên.</span>}
          <div>
            {state.status === 'downloading' ? (
              <button type="button" className="secondary" onClick={onCancel}>Tạm dừng</button>
            ) : null}
            {state.status === 'available' ? (
              <button type="button" className="primary" onClick={onDownload}>
                <Download size={16} /> Tải cập nhật
              </button>
            ) : null}
            {state.status === 'ready' ? (
              <button type="button" className="primary" onClick={onInstall}>
                <Rocket size={16} /> Cài đặt và khởi động lại
              </button>
            ) : null}
            {state.status === 'idle' || state.status === 'current' || state.status === 'error' ? (
              <button type="button" className="primary" onClick={onCheck}>
                <RefreshCw size={16} /> Kiểm tra lại
              </button>
            ) : null}
          </div>
        </footer>
      </section>
    </div>
  )
}
