import { useCallback, useEffect, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent } from 'react'
import {
  AudioLines,
  Captions,
  ChevronDown,
  Download,
  Gauge,
  FolderOpen,
  Library,
  Maximize2,
  Minimize2,
  Minus,
  Settings,
  SlidersHorizontal,
  Sparkles,
  Upload,
  UserRound,
  Video,
  X,
} from 'lucide-react'
import { postToHost } from '../lib/host'
import type { ProjectInfo, VideoInfo } from '../types'
import type { AccountInfo } from '../types'
import { IconButton } from './Ui'

const projectSwitcherWidthStorageKey = 'tool-vietsub:project-switcher-width:v4'
const defaultProjectSwitcherWidth = 180
const minProjectSwitcherWidth = 118
const maxProjectSwitcherWidth = 420

function clampProjectSwitcherWidth(value: number) {
  return Math.min(Math.max(Math.round(value), minProjectSwitcherWidth), maxProjectSwitcherWidth)
}

function readProjectSwitcherWidth() {
  try {
    const saved = Number(window.localStorage.getItem(projectSwitcherWidthStorageKey))
    return Number.isFinite(saved)
      ? clampProjectSwitcherWidth(saved)
      : defaultProjectSwitcherWidth
  } catch {
    return defaultProjectSwitcherWidth
  }
}

type HeaderProps = {
  video: VideoInfo | null
  maximized: boolean
  activeNav: string
  account: AccountInfo
  currentProject: ProjectInfo | null
  onNavChange: (nav: string) => void
  onOpenProjects: () => void
  onOpenVideo: () => void
  onExportVideo: () => void
  onNotify: (title: string, description: string) => void
}

const navItems = [
  { id: 'subtitle', label: 'Phụ đề', icon: Captions },
  { id: 'voice', label: 'Giọng nói', icon: AudioLines },
  { id: 'library', label: 'Kho giọng', icon: Library },
  { id: 'downloads', label: 'Tải về', icon: Download },
  { id: 'account', label: 'Tài khoản', icon: UserRound },
]

export function Header({
  video,
  maximized,
  activeNav,
  account,
  currentProject,
  onNavChange,
  onOpenProjects,
  onOpenVideo,
  onExportVideo,
  onNotify,
}: HeaderProps) {
  const [projectSwitcherWidth, setProjectSwitcherWidth] = useState(readProjectSwitcherWidth)

  useEffect(() => {
    try {
      window.localStorage.setItem(projectSwitcherWidthStorageKey, String(projectSwitcherWidth))
    } catch {
      // The project picker remains resizable if browser storage is unavailable.
    }
  }, [projectSwitcherWidth])

  const beginProjectSwitcherResize = useCallback((event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.button !== 0) return

    event.preventDefault()
    const startX = event.clientX
    const startWidth = projectSwitcherWidth
    document.body.classList.add('is-resizing-columns')

    const handlePointerMove = (pointerEvent: PointerEvent) => {
      setProjectSwitcherWidth(clampProjectSwitcherWidth(startWidth + pointerEvent.clientX - startX))
    }

    const finishResize = () => {
      document.body.classList.remove('is-resizing-columns')
      window.removeEventListener('pointermove', handlePointerMove)
      window.removeEventListener('pointerup', finishResize)
      window.removeEventListener('pointercancel', finishResize)
    }

    window.addEventListener('pointermove', handlePointerMove)
    window.addEventListener('pointerup', finishResize)
    window.addEventListener('pointercancel', finishResize)
  }, [projectSwitcherWidth])

  const resizeProjectSwitcherWithKeyboard = useCallback((event: ReactKeyboardEvent<HTMLDivElement>) => {
    const step = event.shiftKey ? 32 : 16
    const delta = event.key === 'ArrowRight'
      ? step
      : event.key === 'ArrowLeft'
        ? -step
        : 0

    if (delta === 0) return

    event.preventDefault()
    setProjectSwitcherWidth((current) => clampProjectSwitcherWidth(current + delta))
  }, [])

  const resetProjectSwitcherWidth = useCallback(() => {
    setProjectSwitcherWidth(defaultProjectSwitcherWidth)
  }, [])

  const projectLabel = currentProject?.name ?? 'Dự án'

  return (
    <header className="app-header">
      <div className="title-bar">
        <div className="title-brand">
          <img className="app-mark" src="/subvid-icon.png" alt="" aria-hidden="true" />
          <strong>TOOL VIETSUB</strong>
          <span className="studio-label">STUDIO</span>
          <span className="version-label">V1.0</span>
          <span className="preview-badge"><Sparkles size={12} /> Bản thử nghiệm</span>
        </div>

        <div
          className="title-drag-zone"
          onPointerDown={() => postToHost('window:drag')}
          aria-hidden="true"
        />

        <div className="title-status">
          <span>{account.displayName}</span>
        </div>

        <div className="window-actions">
          <button
            type="button"
            aria-label="Thu nhỏ cửa sổ"
            title="Thu nhỏ"
            onClick={() => postToHost('window:minimize')}
          >
            <Minus size={15} />
          </button>
          <button
            type="button"
            aria-label={maximized ? 'Khôi phục cửa sổ' : 'Phóng to cửa sổ'}
            title={maximized ? 'Khôi phục' : 'Phóng to'}
            onClick={() => postToHost('window:maximize')}
          >
            {maximized ? <Minimize2 size={14} /> : <Maximize2 size={14} />}
          </button>
          <button
            type="button"
            className="window-close"
            aria-label="Đóng ứng dụng"
            title="Đóng"
            onClick={() => postToHost('window:close')}
          >
            <X size={16} />
          </button>
        </div>
      </div>

      <div className="navigation-bar">
        <div className="project-switcher-container" style={{ width: `${projectSwitcherWidth}px` }}>
          <button
            type="button"
            className="nav-brand project-switcher"
            onClick={onOpenProjects}
            title={currentProject ? `Dự án: ${currentProject.name}` : 'Mở danh sách dự án'}
          >
            <span className="nav-brand__icon"><Video size={18} /></span>
            <span>{projectLabel}</span>
            <FolderOpen size={13} />
          </button>
          <div
            className="project-switcher-resizer"
            role="separator"
            aria-label="Điều chỉnh chiều rộng thông tin dự án"
            aria-orientation="vertical"
            aria-valuemin={minProjectSwitcherWidth}
            aria-valuemax={maxProjectSwitcherWidth}
            aria-valuenow={projectSwitcherWidth}
            tabIndex={0}
            title="Kéo để xem thêm thông tin dự án. Nhấp đúp để đặt lại."
            onPointerDown={beginProjectSwitcherResize}
            onKeyDown={resizeProjectSwitcherWithKeyboard}
            onDoubleClick={resetProjectSwitcherWidth}
          />
        </div>

        <nav className="primary-nav" aria-label="Điều hướng chính">
          {navItems.map(({ id, label, icon: Icon }) => (
            <button
              key={id}
              type="button"
              className={activeNav === id ? 'is-active' : ''}
              aria-current={activeNav === id ? 'page' : undefined}
              onClick={() => {
                onNavChange(id)
                if (id !== 'subtitle' && id !== 'voice' && id !== 'library' && id !== 'account') {
                  onNotify(label, 'Màn hình này sẽ được hoàn thiện ở bước UI tiếp theo.')
                }
              }}
            >
              <Icon size={19} strokeWidth={1.7} />
              <span>{label}</span>
            </button>
          ))}
        </nav>

        <button type="button" className="import-button" onClick={onOpenVideo}>
          <Video size={17} />
          <span>{video ? video.fileName : 'Nhập video'}</span>
          <small>{video ? 'Đã sẵn sàng' : '00:00'}</small>
          <ChevronDown size={14} />
        </button>

        <div className="navigation-actions">
          <IconButton
            label="Cài đặt"
            onClick={() => onNotify('Cài đặt', 'Bảng cài đặt đang ở chế độ xem trước UI.')}
          >
            <Settings size={18} />
          </IconButton>
          <IconButton
            label="Hiệu suất xử lý"
            onClick={() => onNotify('Hiệu suất', 'Chưa có tác vụ video đang chạy.')}
          >
            <Gauge size={18} />
          </IconButton>
          <IconButton
            label="Thiết lập nhanh"
            onClick={() => onNotify('Thiết lập nhanh', 'Tính năng sẽ được nối sau giai đoạn UI.')}
          >
            <SlidersHorizontal size={18} />
          </IconButton>
          <button
            type="button"
            className="export-button"
            disabled={!video}
            onClick={onExportVideo}
          >
            <Upload size={17} />
            <span>Xuất video</span>
          </button>
        </div>
      </div>
    </header>
  )
}
