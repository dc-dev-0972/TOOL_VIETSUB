import {
  useEffect,
  useRef,
  useState,
  type DragEvent,
  type FormEvent,
  type KeyboardEvent as ReactKeyboardEvent,
} from 'react'
import {
  AlertTriangle,
  ExternalLink,
  Film,
  FolderOpen,
  LoaderCircle,
  MoreHorizontal,
  PencilLine,
  Play,
  Plus,
  Search,
  Trash2,
  UploadCloud,
  X,
} from 'lucide-react'
import {
  formatProjectDuration,
  formatRelativeTimeVi,
  formatResolutionBadge,
  getStageLabel,
  resolveProjectStage,
  type HomeViewMode,
} from '../lib/homeProjects'
import type { ProjectSummaryInfo } from '../types'

type HomeWorkspaceProps = {
  totalProjectCount: number
  projects: ProjectSummaryInfo[]
  viewMode: HomeViewMode
  currentProjectId: string | null
  busy: boolean
  onOpenProject: (projectId: string) => void
  onCreateProject: () => void
  onCreateProjectWithVideo: () => void
  onRenameProject: (projectId: string, name: string) => void
  onDeleteProject: (projectId: string) => void
  onOpenProjectFolder: (projectId: string, target: 'project' | 'export') => void
  onResetFilters: () => void
  onDropVideo: (file: File) => void
}

export function HomeWorkspace({
  totalProjectCount,
  projects,
  viewMode,
  currentProjectId,
  busy,
  onOpenProject,
  onCreateProject,
  onCreateProjectWithVideo,
  onRenameProject,
  onDeleteProject,
  onOpenProjectFolder,
  onResetFilters,
  onDropVideo,
}: HomeWorkspaceProps) {
  const [openMenuProjectId, setOpenMenuProjectId] = useState<string | null>(null)
  const [renamingProject, setRenamingProject] = useState<ProjectSummaryInfo | null>(null)
  const [renameDraft, setRenameDraft] = useState('')
  const [deletingProject, setDeletingProject] = useState<ProjectSummaryInfo | null>(null)
  const [failedThumbnails, setFailedThumbnails] = useState<Record<string, true>>({})
  const [draggingFile, setDraggingFile] = useState(false)
  const renameInputRef = useRef<HTMLInputElement>(null)
  const dragDepthRef = useRef(0)

  useEffect(() => {
    if (!renamingProject) return
    setRenameDraft(renamingProject.name)
    const timer = window.setTimeout(() => {
      renameInputRef.current?.focus()
      renameInputRef.current?.select()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [renamingProject])

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      if (renamingProject && !busy) {
        setRenamingProject(null)
        return
      }
      if (deletingProject && !busy) {
        setDeletingProject(null)
        return
      }
      if (openMenuProjectId) {
        setOpenMenuProjectId(null)
      }
    }

    window.addEventListener('keydown', handleKeyDown)
    return () => window.removeEventListener('keydown', handleKeyDown)
  }, [busy, deletingProject, openMenuProjectId, renamingProject])

  useEffect(() => {
    if (!openMenuProjectId) return

    const handlePointerDown = (event: PointerEvent) => {
      const target = event.target as HTMLElement | null
      if (target && !target.closest('[data-home-card-menu="true"]')) {
        setOpenMenuProjectId(null)
      }
    }

    document.addEventListener('pointerdown', handlePointerDown)
    return () => document.removeEventListener('pointerdown', handlePointerDown)
  }, [openMenuProjectId])

  const handleCardKeyDown = (event: ReactKeyboardEvent<HTMLElement>, projectId: string) => {
    if (event.target !== event.currentTarget) return
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault()
      if (!busy) onOpenProject(projectId)
    }
  }

  const handleDrop = (event: DragEvent<HTMLElement>) => {
    event.preventDefault()
    dragDepthRef.current = 0
    setDraggingFile(false)
    const file = event.dataTransfer.files.item(0)
    if (file) onDropVideo(file)
  }

  const submitRename = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const normalized = renameDraft.trim()
    if (!renamingProject || !normalized || busy) return
    if (normalized !== renamingProject.name) {
      onRenameProject(renamingProject.projectId, normalized)
    }
    setRenamingProject(null)
  }

  const confirmDelete = () => {
    if (!deletingProject || busy) return
    onDeleteProject(deletingProject.projectId)
    setDeletingProject(null)
  }

  const renderCardMenu = (project: ProjectSummaryInfo) => {
    const menuOpen = openMenuProjectId === project.projectId
    return (
      <div className="home-card-menu" data-home-card-menu="true">
        <button
          type="button"
          className={`home-card-menu__trigger ${menuOpen ? 'is-open' : ''}`}
          aria-label={`Tùy chọn cho ${project.name}`}
          aria-haspopup="menu"
          aria-expanded={menuOpen}
          disabled={busy}
          onClick={(event) => {
            event.stopPropagation()
            setOpenMenuProjectId((current) => current === project.projectId ? null : project.projectId)
          }}
        >
          <MoreHorizontal size={15} />
        </button>

        {menuOpen ? (
          <div
            className="home-card-menu__popover"
            role="menu"
            aria-label={`Thao tác cho ${project.name}`}
            onClick={(event) => event.stopPropagation()}
          >
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setOpenMenuProjectId(null)
                onOpenProject(project.projectId)
              }}
            >
              <Play size={14} />
              <span>Mở chỉnh sửa</span>
            </button>
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setOpenMenuProjectId(null)
                setRenamingProject(project)
              }}
            >
              <PencilLine size={14} />
              <span>Đổi tên dự án</span>
            </button>
            {project.latestExportPath ? (
              <button
                type="button"
                role="menuitem"
                onClick={() => {
                  setOpenMenuProjectId(null)
                  onOpenProjectFolder(project.projectId, 'export')
                }}
              >
                <ExternalLink size={14} />
                <span>Mở vị trí video đã xuất</span>
              </button>
            ) : null}
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setOpenMenuProjectId(null)
                onOpenProjectFolder(project.projectId, 'project')
              }}
            >
              <FolderOpen size={14} />
              <span>Mở thư mục dự án</span>
            </button>
            <div className="home-card-menu__divider" role="separator" />
            <button
              type="button"
              role="menuitem"
              className="is-danger"
              onClick={() => {
                setOpenMenuProjectId(null)
                setDeletingProject(project)
              }}
            >
              <Trash2 size={14} />
              <span>Xóa dự án</span>
            </button>
          </div>
        ) : null}
      </div>
    )
  }

  return (
    <main
      id="editor-workspace"
      className={`home-workspace ${draggingFile ? 'is-dragging' : ''}`}
      onDragEnter={(event) => {
        event.preventDefault()
        dragDepthRef.current += 1
        setDraggingFile(true)
      }}
      onDragLeave={(event) => {
        event.preventDefault()
        dragDepthRef.current -= 1
        if (dragDepthRef.current <= 0) setDraggingFile(false)
      }}
      onDragOver={(event) => event.preventDefault()}
      onDrop={handleDrop}
    >
      <div className="home-workspace__inner">
        {totalProjectCount === 0 ? (
          <section className="home-empty" aria-label="Chưa có video nào">
            <span className="home-empty__icon"><Film size={28} /></span>
            <h2>Chưa có video nào được chỉnh sửa</h2>
            <p>
              Tạo dự án mới hoặc chọn ngay một video trên máy để bắt đầu tạo phụ đề, dịch và lồng tiếng Việt.
            </p>
            <div className="home-empty__actions">
              <button
                type="button"
                className="home-empty__primary"
                disabled={busy}
                onClick={onCreateProjectWithVideo}
              >
                <UploadCloud size={17} />
                Chọn video để bắt đầu
              </button>
              <button
                type="button"
                className="home-empty__secondary"
                disabled={busy}
                onClick={onCreateProject}
              >
                <Plus size={16} />
                Tạo dự án trống
              </button>
            </div>
            <small>Hỗ trợ MP4 · MKV · MOV · WEBM · Có thể kéo thả trực tiếp vào đây</small>
          </section>
        ) : projects.length === 0 ? (
          <section className="home-empty home-empty--filtered" role="status">
            <span className="home-empty__icon"><Search size={24} /></span>
            <h2>Không tìm thấy dự án phù hợp</h2>
            <p>Thử đổi từ khóa tìm kiếm hoặc đặt lại bộ lọc trên thanh tiêu đề.</p>
            <button
              type="button"
              className="home-empty__secondary"
              onClick={onResetFilters}
            >
              Xóa bộ lọc
            </button>
          </section>
        ) : viewMode === 'grid' ? (
          <section className="home-grid" aria-label="Danh sách video đã chỉnh sửa">
            {projects.map((project) => {
              const stage = resolveProjectStage(project)
              const resolution = formatResolutionBadge(project.videoWidth, project.videoHeight)
              const durationLabel = formatProjectDuration(project.durationSeconds)
              const relativeTime = formatRelativeTimeVi(project.updatedAtUtc)
              const isCurrent = currentProjectId === project.projectId
              const showThumbnail = Boolean(project.thumbnailUrl) && !failedThumbnails[project.thumbnailUrl!]

              return (
                <article
                  key={project.projectId}
                  className={`home-card ${isCurrent ? 'is-current' : ''} ${openMenuProjectId === project.projectId ? 'has-open-menu' : ''}`}
                  tabIndex={0}
                  role="button"
                  aria-label={`Mở dự án ${project.name}`}
                  onClick={() => {
                    if (!busy) onOpenProject(project.projectId)
                  }}
                  onKeyDown={(event) => handleCardKeyDown(event, project.projectId)}
                >
                  <div className={`home-card__thumb ${resolution?.isPortrait ? 'is-portrait' : ''}`}>
                    {showThumbnail ? (
                      <>
                        {resolution?.isPortrait ? (
                          <img
                            className="home-card__thumb-backdrop"
                            src={project.thumbnailUrl!}
                            alt=""
                            aria-hidden="true"
                          />
                        ) : null}
                        <img
                          className="home-card__thumb-image"
                          src={project.thumbnailUrl!}
                          alt=""
                          loading="lazy"
                          onError={() => {
                            if (!project.thumbnailUrl) return
                            setFailedThumbnails((current) => ({ ...current, [project.thumbnailUrl!]: true }))
                          }}
                        />
                      </>
                    ) : (
                      <div className="home-card__thumb-placeholder" aria-hidden="true">
                        <Film size={22} />
                        <span>{project.sourceFileName ? 'Đang tạo ảnh...' : 'Chưa nhập video'}</span>
                      </div>
                    )}

                    <div className="home-card__thumb-badges">
                      {resolution ? (
                        <span className="home-card__resolution">{resolution.label}</span>
                      ) : null}
                      {isCurrent ? (
                        <span className="home-card__current-tag">Đang mở</span>
                      ) : null}
                    </div>

                    {durationLabel ? (
                      <span className="home-card__duration">{durationLabel}</span>
                    ) : null}

                    <span className="home-card__play-cue" aria-hidden="true">
                      {busy && isCurrent ? <LoaderCircle size={17} className="spin" /> : <Play size={16} fill="currentColor" />}
                    </span>
                  </div>

                  <div className="home-card__body">
                    <h2 title={project.name}>{project.name}</h2>
                    <p title={project.sourceFileName ?? undefined}>
                      <span>{project.sourceFileName ?? 'Chưa nhập video'}</span>
                      {relativeTime ? <> · <time dateTime={project.updatedAtUtc}>{relativeTime}</time></> : null}
                    </p>
                    <div className="home-card__footer">
                      <span className={`home-stage-pill home-stage-pill--${stage}`}>
                        {getStageLabel(stage)}
                      </span>
                      {renderCardMenu(project)}
                    </div>
                  </div>
                </article>
              )
            })}
          </section>
        ) : (
          <section className="home-list" aria-label="Danh sách video đã chỉnh sửa">
            {projects.map((project) => {
              const stage = resolveProjectStage(project)
              const resolution = formatResolutionBadge(project.videoWidth, project.videoHeight)
              const durationLabel = formatProjectDuration(project.durationSeconds)
              const relativeTime = formatRelativeTimeVi(project.updatedAtUtc)
              const isCurrent = currentProjectId === project.projectId
              const showThumbnail = Boolean(project.thumbnailUrl) && !failedThumbnails[project.thumbnailUrl!]

              return (
                <article
                  key={project.projectId}
                  className={`home-list-row ${isCurrent ? 'is-current' : ''} ${openMenuProjectId === project.projectId ? 'has-open-menu' : ''}`}
                  tabIndex={0}
                  role="button"
                  aria-label={`Mở dự án ${project.name}`}
                  onClick={() => {
                    if (!busy) onOpenProject(project.projectId)
                  }}
                  onKeyDown={(event) => handleCardKeyDown(event, project.projectId)}
                >
                  <div className={`home-list-row__thumb ${resolution?.isPortrait ? 'is-portrait' : ''}`}>
                    {showThumbnail ? (
                      <img
                        src={project.thumbnailUrl!}
                        alt=""
                        loading="lazy"
                        onError={() => {
                          if (!project.thumbnailUrl) return
                          setFailedThumbnails((current) => ({ ...current, [project.thumbnailUrl!]: true }))
                        }}
                      />
                    ) : (
                      <Film size={16} aria-hidden="true" />
                    )}
                  </div>
                  <div className="home-list-row__copy">
                    <div className="home-list-row__title">
                      <strong title={project.name}>{project.name}</strong>
                      {isCurrent ? <span className="home-card__current-tag">Đang mở</span> : null}
                    </div>
                    <small>{project.sourceFileName ?? 'Chưa nhập video'}</small>
                  </div>
                  <span className="home-list-row__meta">
                    {resolution ? <em>{resolution.label}</em> : null}
                    {durationLabel ? <code>{durationLabel}</code> : <span>—</span>}
                  </span>
                  <time className="home-list-row__time" dateTime={project.updatedAtUtc}>
                    {relativeTime}
                  </time>
                  <span className={`home-stage-pill home-stage-pill--${stage}`}>
                    {getStageLabel(stage)}
                  </span>
                  {renderCardMenu(project)}
                </article>
              )
            })}
          </section>
        )}
      </div>

      {draggingFile ? (
        <div className="drop-overlay" aria-hidden="true">
          <UploadCloud size={36} />
          <strong>Thả video để tạo dự án mới</strong>
        </div>
      ) : null}

      {renamingProject ? (
        <div
          className="workspace-dialog-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget && !busy) setRenamingProject(null)
          }}
        >
          <section
            className="home-action-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="home-rename-dialog-title"
          >
            <header>
              <div>
                <span>CẬP NHẬT DỰ ÁN</span>
                <h2 id="home-rename-dialog-title">Đổi tên dự án</h2>
              </div>
              <button
                type="button"
                aria-label="Đóng"
                disabled={busy}
                onClick={() => setRenamingProject(null)}
              >
                <X size={17} />
              </button>
            </header>
            <form onSubmit={submitRename}>
              <label htmlFor="home-rename-input">Tên dự án mới</label>
              <input
                ref={renameInputRef}
                id="home-rename-input"
                type="text"
                value={renameDraft}
                maxLength={120}
                disabled={busy}
                onChange={(event) => setRenameDraft(event.target.value)}
                required
              />
              <footer>
                <button type="button" className="is-secondary" disabled={busy} onClick={() => setRenamingProject(null)}>
                  Hủy
                </button>
                <button
                  type="submit"
                  className="is-primary"
                  disabled={busy || !renameDraft.trim() || renameDraft.trim() === renamingProject.name}
                >
                  Lưu tên
                </button>
              </footer>
            </form>
          </section>
        </div>
      ) : null}

      {deletingProject ? (
        <div
          className="workspace-dialog-backdrop"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget && !busy) setDeletingProject(null)
          }}
        >
          <section
            className="home-action-dialog home-action-dialog--danger"
            role="alertdialog"
            aria-modal="true"
            aria-labelledby="home-delete-dialog-title"
          >
            <header>
              <div>
                <span>XÁC NHẬN XÓA</span>
                <h2 id="home-delete-dialog-title">Xóa dự án khỏi máy?</h2>
              </div>
              <button
                type="button"
                aria-label="Đóng"
                disabled={busy}
                onClick={() => setDeletingProject(null)}
              >
                <X size={17} />
              </button>
            </header>
            <div className="home-action-dialog__body">
              <div className="home-action-dialog__warning">
                <AlertTriangle size={18} />
                <p>
                  Dự án <strong>{deletingProject.name}</strong> cùng toàn bộ phụ đề, audio tạm và dữ liệu trong workspace sẽ bị xóa. Video gốc bên ngoài thư mục dự án không bị ảnh hưởng.
                </p>
              </div>
              <footer>
                <button type="button" className="is-secondary" disabled={busy} onClick={() => setDeletingProject(null)}>
                  Hủy
                </button>
                <button type="button" className="is-danger" disabled={busy} onClick={confirmDelete}>
                  <Trash2 size={15} />
                  Xóa dự án
                </button>
              </footer>
            </div>
          </section>
        </div>
      ) : null}
    </main>
  )
}
