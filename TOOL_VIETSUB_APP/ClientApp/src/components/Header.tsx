import { useEffect, useRef, useState } from 'react'
import {
  ChevronDown,
  Filter,
  Home,
  LayoutGrid,
  List,
  Mic,
  Plus,
  RotateCcw,
  Scissors,
  Search,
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
import type { ThemeMode } from '../lib/theme'
import type { AccountInfo, ProjectInfo, VideoInfo } from '../types'
import { BrandMark } from './BrandMark'
import { IconButton } from './Ui'
import {
  CloseControlIcon,
  MaximizeRestoreControlIcon,
  MinimizeControlIcon,
  ThemeMorphIcon,
} from './WindowControlIcons'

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
  theme: ThemeMode
  onToggleTheme: () => void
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
  { id: 'subtitle', label: 'Biên tập', icon: Scissors },
  { id: 'library', label: 'Kho giọng', icon: Mic },
  { id: 'account', label: 'Tài khoản', icon: UserRound },
]

const homeFilterOptions: Array<{ value: HomeFilter, label: string }> = [
  { value: 'all', label: 'Tất cả' },
  { value: 'editing', label: 'Đang sửa' },
  { value: 'exported', label: 'Đã xuất' },
  { value: 'recovery', label: 'Phục hồi' },
]

const homeSortOptions: Array<{ value: HomeSort, label: string }> = [
  { value: 'newest', label: 'Mới nhất' },
  { value: 'oldest', label: 'Cũ nhất' },
  { value: 'name', label: 'Tên A–Z' },
  { value: 'duration', label: 'Thời lượng' },
]

export function Header({
  video,
  maximized,
  activeNav,
  theme,
  onToggleTheme,
  account,
  currentProject,
  homeControls,
  onNavChange,
  onOpenProjects,
  onCreateProject,
  onOpenVideo,
  onExportVideo,
}: HeaderProps) {
  const [filterPopupOpen, setFilterPopupOpen] = useState(false)
  const filterPopoverRef = useRef<HTMLDivElement>(null)
  const homeSearchRef = useRef<HTMLInputElement>(null)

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

  const projectLabel = currentProject?.name ?? 'Chọn dự án'
  const hasActiveHomeFilter = Boolean(
    homeControls && (homeControls.filter !== 'all' || homeControls.sort !== 'newest'),
  )
  const hasResettableHomeFilter = Boolean(
    homeControls && (hasActiveHomeFilter || homeControls.query.trim().length > 0),
  )
  const themeToggleLabel = theme === 'dark' ? 'Chuyển sang chế độ sáng' : 'Chuyển sang chế độ tối'

  return (
    <header className="app-header app-header--studio">
      <div className="studio-titlebar">
        <div className="studio-titlebar__left">
          <button
            type="button"
            className="brand-home-trigger"
            onClick={() => onNavChange('home')}
            title={`TOOL VIETSUB · ${account.displayName}`}
          >
            <BrandMark size={20} />
            <strong>TOOL VIETSUB</strong>
          </button>

          {activeNav !== 'home' ? (
            <button
              type="button"
              className="header-project-pill"
              onClick={onOpenProjects}
              title={currentProject ? `Dự án: ${currentProject.name}` : 'Mở danh sách dự án'}
            >
              <span>{projectLabel}</span>
              <ChevronDown size={13} />
            </button>
          ) : null}
        </div>

        <div
          className="header-drag-spacer"
          onPointerDown={() => postToHost('window:drag')}
          onDoubleClick={() => postToHost('window:maximize')}
          aria-hidden="true"
        />

        <div className="studio-window-actions">
          <button
            type="button"
            className="window-minimize"
            aria-label="Thu nhỏ cửa sổ"
            title="Thu nhỏ"
            onClick={() => postToHost('window:minimize')}
          >
            <MinimizeControlIcon size={12.5} />
          </button>
          <button
            type="button"
            className={`window-maximize ${maximized ? 'is-maximized' : ''}`}
            aria-label={maximized ? 'Khôi phục cửa sổ' : 'Phóng to cửa sổ'}
            title={maximized ? 'Khôi phục' : 'Phóng to'}
            onClick={() => postToHost('window:maximize')}
          >
            <MaximizeRestoreControlIcon maximized={maximized} size={12} />
          </button>
          <button
            type="button"
            className="window-close"
            aria-label="Đóng ứng dụng"
            title="Đóng"
            onClick={() => postToHost('window:close')}
          >
            <CloseControlIcon size={12.5} />
          </button>
        </div>
      </div>

      <div className="studio-navbar">
        <div className="studio-navbar__inner">
          <nav className="studio-nav-tabs" aria-label="Điều hướng chính">
            {navItems.map(({ id, label, icon: Icon }) => (
              <button
                key={id}
                type="button"
                className={activeNav === id ? 'is-active' : ''}
                aria-current={activeNav === id ? 'page' : undefined}
                onClick={() => onNavChange(id)}
              >
                <Icon size={16} strokeWidth={1.85} />
                <span>{label}</span>
              </button>
            ))}
          </nav>

          <div className="studio-nav-actions">
            {activeNav === 'home' ? (
              <>
                {homeControls ? (
                  <div className="header-home-controls">
                    <label className="header-home-search">
                      <Search size={15} aria-hidden="true" />
                      <input
                        ref={homeSearchRef}
                        type="search"
                        value={homeControls.query}
                        placeholder="Tìm kiếm..."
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
                        size="small"
                        className={`header-tool-btn header-home-filter__trigger ${hasActiveHomeFilter ? 'has-active-filter' : ''}`}
                        active={filterPopupOpen || hasActiveHomeFilter}
                        aria-haspopup="dialog"
                        aria-expanded={filterPopupOpen}
                        onClick={() => setFilterPopupOpen((current) => !current)}
                      >
                        <Filter size={15} strokeWidth={1.9} />
                        {hasActiveHomeFilter ? <span className="header-home-filter__dot" aria-hidden="true" /> : null}
                      </IconButton>

                      {filterPopupOpen ? (
                        <section
                          className="header-home-filter__popover"
                          role="dialog"
                          aria-label="Bộ lọc và tùy chọn hiển thị"
                        >
                          <div className="header-home-filter__section">
                            <div className="header-home-filter__section-head">
                              <span className="header-home-filter__label">Trạng thái</span>
                              {hasResettableHomeFilter ? (
                                <button
                                  type="button"
                                  className="header-home-filter__reset"
                                  onClick={homeControls.onReset}
                                >
                                  <RotateCcw size={11} />
                                  Đặt lại
                                </button>
                              ) : null}
                            </div>
                            <div className="header-home-filter__chip-row" role="group" aria-label="Lọc theo trạng thái">
                              {homeFilterOptions.map((option) => {
                                const active = homeControls.filter === option.value
                                const count = homeControls.filterCounts[option.value]
                                return (
                                  <button
                                    key={option.value}
                                    type="button"
                                    className={active ? 'is-active' : ''}
                                    aria-pressed={active}
                                    title={`${option.label} (${count})`}
                                    onClick={() => homeControls.onFilterChange(option.value)}
                                  >
                                    {option.label}
                                  </button>
                                )
                              })}
                            </div>
                          </div>

                          <div className="header-home-filter__section">
                            <span className="header-home-filter__label">Sắp xếp</span>
                            <div className="header-home-filter__chip-row" role="radiogroup" aria-label="Sắp xếp dự án">
                              {homeSortOptions.map((option) => {
                                const selected = homeControls.sort === option.value
                                return (
                                  <button
                                    key={option.value}
                                    type="button"
                                    role="radio"
                                    aria-checked={selected}
                                    className={selected ? 'is-active' : ''}
                                    onClick={() => homeControls.onSortChange(option.value)}
                                  >
                                    {option.label}
                                  </button>
                                )
                              })}
                            </div>
                          </div>

                          <div className="header-home-filter__section">
                            <span className="header-home-filter__label">Hiển thị</span>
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
                  label={themeToggleLabel}
                  size="small"
                  className="header-tool-btn"
                  onClick={onToggleTheme}
                >
                  <ThemeMorphIcon theme={theme} size={16} />
                </IconButton>

                <button
                  type="button"
                  className="header-primary-cta"
                  onClick={onCreateProject}
                >
                  <Plus size={15} strokeWidth={2.4} />
                  <span>Dự án mới</span>
                </button>
              </>
            ) : (
              <>
                <button
                  type="button"
                  className="header-import-pill"
                  onClick={onOpenVideo}
                  title={video ? `Video hiện tại: ${video.fileName} — nhấn để đổi video` : 'Nhập video từ máy'}
                >
                  <Video size={14} />
                  <span>{video ? 'Đổi video' : 'Nhập video'}</span>
                </button>

                <IconButton
                  label={themeToggleLabel}
                  size="small"
                  className="header-tool-btn"
                  onClick={onToggleTheme}
                >
                  <ThemeMorphIcon theme={theme} size={16} />
                </IconButton>

                <button
                  type="button"
                  className="header-primary-cta"
                  disabled={!video}
                  onClick={onExportVideo}
                >
                  <Upload size={14} strokeWidth={2.2} />
                  <span>Xuất video</span>
                </button>
              </>
            )}
          </div>
        </div>
      </div>
    </header>
  )
}
