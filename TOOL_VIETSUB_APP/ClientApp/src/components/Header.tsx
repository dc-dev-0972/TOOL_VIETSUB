import { useCallback, useEffect, useRef, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent } from 'react'
import {
  AudioLines,
  Captions,
  Check,
  ChevronDown,
  Download,
  Filter,
  FolderOpen,
  Gauge,
  Home,
  LayoutGrid,
  Library,
  List,
  Maximize2,
  Minimize2,
  Minus,
  Plus,
  RotateCcw,
  Search,
  Settings,
  SlidersHorizontal,
  Sparkles,
  Upload,
  UserRound,
  Video,
  X,
} from 'lucide-react'
import {
  type HomeFilter,
  type HomeSort,
  type HomeViewMode,
} from '../lib/homeProjects'
import { postToHost } from '../lib/host'
import type { AccountInfo, ProjectInfo, VideoInfo } from '../types'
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

export type HomeControlsProps = {
  query: string
  filter: HomeFilter
  sort: HomeSort
  viewMode: HomeViewMode
  filterCounts: Record<HomeFilter, number>
  visibleCount: number
  onQueryChange: (value: string) => void
  onFilterChange: (filter: HomeFilter) => void
  onSortChange: (sort: HomeSort) => void
  onViewModeChange: (viewMode: HomeViewMode) => void
  onReset: () => void
}

type HeaderProps = {
  video: VideoInfo | null
  maximized: boolean
  activeNav: string
  account: AccountInfo
  currentProject: ProjectInfo | null
  homeControls?: HomeControlsProps
  onNavChange: (nav: string) => void
  onOpenProjects: () => void
  onCreateProject: () => void
  onOpenVideo: () => void
  onExportVideo: () => void
  onNotify: (title: string, description: string) => void
}

const navItems = [
  { id: 'home', label: 'Trang chủ', icon: Home },
  { id: 'subtitle', label: 'Biên tập', icon: Captions },
  { id: 'voice', label: 'Giọng nói', icon: AudioLines },
  { id: 'library', label: 'Kho giọng', icon: Library },
  { id: 'downloads', label: 'Tải về', icon: Download },
  { id: 'account', label: 'Tài khoản', icon: UserRound },
]

const homeFilterOptions: Array<{ value: HomeFilter, label: string }> = [
  { value: 'all', label: 'Tất cả' },
  { value: 'editing', label: 'Đang chỉnh sửa' },
  { value: 'exported', label: 'Đã xuất' },
  { value: 'recovery', label: 'Cần phục hồi' },
]

const homeSortOptions: Array<{ value: HomeSort, label: string }> = [
  { value: 'newest', label: 'Mới nhất' },
  { value: 'oldest', label: 'Cũ nhất' },
  { value: 'name', label: 'Tên A–Z' },
  { value: 'duration', label: 'Thời lượng dài nhất' },
]

export function Header({
  video,
  maximized,
  activeNav,
  account,
  currentProject,
  homeControls,
  onNavChange,
  onOpenProjects,
  onCreateProject,
  onOpenVideo,
  onExportVideo,
  onNotify,
}: HeaderProps) {
  const [projectSwitcherWidth, setProjectSwitcherWidth] = useState(readProjectSwitcherWidth)
  const [filterPopupOpen, setFilterPopupOpen] = useState(false)
  const filterPopoverRef = useRef<HTMLDivElement>(null)
  const homeSearchRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    try {
      window.localStorage.setItem(projectSwitcherWidthStorageKey, String(projectSwitcherWidth))
    } catch {
      // The project picker remains resizable if browser storage is unavailable.
    }
  }, [projectSwitcherWidth])

  useEffect(() => {
    if (activeNav !== 'home') {
      setFilterPopupOpen(false)
    }
  }, [activeNav])

  useEffect(() => {
    if (!filterPopupOpen) return

    const handlePointerDown = (event: PointerEvent) => {
      const target = event.target as HTMLElement | null
      if (target && !filterPopoverRef.current?.contains(target)) {
        setFilterPopupOpen(false)
      }
    }
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setFilterPopupOpen(false)
    }

    document.addEventListener('pointerdown', handlePointerDown)
    window.addEventListener('keydown', handleKeyDown)
    return () => {
      document.removeEventListener('pointerdown', handlePointerDown)
      window.removeEventListener('keydown', handleKeyDown)
    }
  }, [filterPopupOpen])

  useEffect(() => {
    if (activeNav !== 'home') return

    const focusSearchShortcut = (event: KeyboardEvent) => {
      if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey) return
      const activeTag = (document.activeElement as HTMLElement | null)?.tagName
      if (activeTag === 'INPUT' || activeTag === 'TEXTAREA' || activeTag === 'SELECT') return
      if (document.querySelector('[role="dialog"], [role="alertdialog"]')) return
      event.preventDefault()
      homeSearchRef.current?.focus()
    }

    window.addEventListener('keydown', focusSearchShortcut)
    return () => window.removeEventListener('keydown', focusSearchShortcut)
  }, [activeNav])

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
  const hasActiveHomeFilter = Boolean(
    homeControls && (homeControls.filter !== 'all' || homeControls.sort !== 'newest'),
  )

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

      <div className={`navigation-bar ${activeNav === 'home' ? 'navigation-bar--home' : ''}`}>
        {activeNav !== 'home' ? (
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
        ) : null}

        <nav className="primary-nav" aria-label="Điều hướng chính">
          {navItems.map(({ id, label, icon: Icon }) => (
            <button
              key={id}
              type="button"
              className={activeNav === id ? 'is-active' : ''}
              aria-current={activeNav === id ? 'page' : undefined}
              onClick={() => {
                if (id === 'downloads') {
                  onNotify(label, 'Màn hình này sẽ được hoàn thiện ở bước UI tiếp theo.')
                  return
                }
                onNavChange(id)
              }}
            >
              <Icon size={19} strokeWidth={1.7} />
              <span>{label}</span>
            </button>
          ))}
        </nav>

        {activeNav === 'home' ? (
          <div className="navigation-actions navigation-actions--home">
            {homeControls ? (
              <div className="header-home-controls">
                <label className="header-home-search">
                  <Search size={15} aria-hidden="true" />
                  <input
                    ref={homeSearchRef}
                    type="search"
                    value={homeControls.query}
                    placeholder="Tìm theo tên dự án hoặc file..."
                    aria-label="Tìm theo tên dự án hoặc file"
                    onChange={(event) => homeControls.onQueryChange(event.target.value)}
                  />
                  {homeControls.query ? (
                    <button
                      type="button"
                      className="header-home-search__clear"
                      aria-label="Xóa từ khóa tìm kiếm"
                      onClick={() => homeControls.onQueryChange('')}
                    >
                      <X size={13} />
                    </button>
                  ) : null}
                </label>

                <div ref={filterPopoverRef} className="header-home-filter">
                  <IconButton
                    label="Lọc, sắp xếp và hiển thị"
                    className={`header-home-filter__trigger ${hasActiveHomeFilter ? 'has-active-filter' : ''}`}
                    active={filterPopupOpen || hasActiveHomeFilter}
                    aria-haspopup="dialog"
                    aria-expanded={filterPopupOpen}
                    onClick={() => setFilterPopupOpen((current) => !current)}
                  >
                    <Filter size={17} />
                    {hasActiveHomeFilter ? <span className="header-home-filter__dot" aria-hidden="true" /> : null}
                  </IconButton>

                  {filterPopupOpen ? (
                    <section
                      className="header-home-filter__popover"
                      role="dialog"
                      aria-label="Bộ lọc và tùy chọn hiển thị"
                    >
                      <header className="header-home-filter__header">
                        <div>
                          <strong>Bộ lọc &amp; hiển thị</strong>
                          <small>{homeControls.visibleCount} / {homeControls.filterCounts.all} dự án</small>
                        </div>
                        {hasActiveHomeFilter || homeControls.query.trim() ? (
                          <button
                            type="button"
                            className="header-home-filter__reset"
                            onClick={() => {
                              homeControls.onReset()
                            }}
                          >
                            <RotateCcw size={12} />
                            Đặt lại
                          </button>
                        ) : null}
                      </header>

                      <div className="header-home-filter__section">
                        <span className="header-home-filter__label">Trạng thái</span>
                        <div className="header-home-filter__pills" role="group" aria-label="Lọc theo trạng thái">
                          {homeFilterOptions.map((option) => {
                            const active = homeControls.filter === option.value
                            const count = homeControls.filterCounts[option.value]
                            return (
                              <button
                                key={option.value}
                                type="button"
                                className={active ? 'is-active' : ''}
                                aria-pressed={active}
                                onClick={() => homeControls.onFilterChange(option.value)}
                              >
                                <span>{option.label}</span>
                                <em>{count}</em>
                              </button>
                            )
                          })}
                        </div>
                      </div>

                      <div className="header-home-filter__section">
                        <span className="header-home-filter__label">Sắp xếp</span>
                        <div className="header-home-filter__sort-list" role="radiogroup" aria-label="Sắp xếp dự án">
                          {homeSortOptions.map((option) => {
                            const selected = homeControls.sort === option.value
                            return (
                              <button
                                key={option.value}
                                type="button"
                                role="radio"
                                aria-checked={selected}
                                className={selected ? 'is-selected' : ''}
                                onClick={() => homeControls.onSortChange(option.value)}
                              >
                                <span>{option.label}</span>
                                {selected ? <Check size={14} /> : null}
                              </button>
                            )
                          })}
                        </div>
                      </div>

                      <div className="header-home-filter__section">
                        <span className="header-home-filter__label">Kiểu hiển thị</span>
                        <div className="header-home-filter__view-modes" role="group" aria-label="Kiểu hiển thị">
                          <button
                            type="button"
                            className={homeControls.viewMode === 'grid' ? 'is-active' : ''}
                            aria-pressed={homeControls.viewMode === 'grid'}
                            onClick={() => homeControls.onViewModeChange('grid')}
                          >
                            <LayoutGrid size={14} />
                            <span>Lưới</span>
                          </button>
                          <button
                            type="button"
                            className={homeControls.viewMode === 'list' ? 'is-active' : ''}
                            aria-pressed={homeControls.viewMode === 'list'}
                            onClick={() => homeControls.onViewModeChange('list')}
                          >
                            <List size={14} />
                            <span>Danh sách</span>
                          </button>
                        </div>
                      </div>
                    </section>
                  ) : null}
                </div>
              </div>
            ) : null}

            <IconButton
              label="Cài đặt"
              onClick={() => onNavChange('account')}
            >
              <Settings size={18} />
            </IconButton>
            <button
              type="button"
              className="export-button new-project-button"
              onClick={onCreateProject}
            >
              <Plus size={17} />
              <span>Dự án mới</span>
            </button>
          </div>
        ) : (
          <>
            <button type="button" className="import-button" onClick={onOpenVideo}>
              <Video size={17} />
              <span>{video ? video.fileName : 'Nhập video'}</span>
              <small>{video ? 'Đã sẵn sàng' : '00:00'}</small>
              <ChevronDown size={14} />
            </button>

            <div className="navigation-actions">
              <IconButton
                label="Cài đặt"
                onClick={() => onNavChange('account')}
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
          </>
        )}
      </div>
    </header>
  )
}
