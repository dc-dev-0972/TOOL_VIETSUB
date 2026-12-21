import type { ProjectSummaryInfo, ProjectWorkflowStage } from '../types'

export type HomeFilter = 'all' | 'editing' | 'exported' | 'recovery'
export type HomeSort = 'newest' | 'oldest' | 'name' | 'duration'
export type HomeViewMode = 'grid' | 'list'

export type ResolutionBadgeInfo = {
  label: string
  isPortrait: boolean
}

const validStages = new Set<ProjectWorkflowStage>([
  'draft',
  'editing',
  'translated',
  'voiced',
  'exported',
  'recovery',
])

export function resolveProjectStage(project: ProjectSummaryInfo): ProjectWorkflowStage {
  if (project.needsRecovery) return 'recovery'
  const raw = project.workflowStage?.trim().toLowerCase() as ProjectWorkflowStage | undefined
  if (raw && validStages.has(raw)) return raw
  if (project.latestExportPath) return 'exported'
  if (project.status.toUpperCase() === 'COMPLETED') return 'exported'
  if (project.sourceFileName) return 'editing'
  return 'draft'
}

export function getStageLabel(stage: ProjectWorkflowStage): string {
  switch (stage) {
    case 'exported':
      return 'Đã xuất'
    case 'voiced':
      return 'Đã tạo giọng'
    case 'translated':
      return 'Đã dịch'
    case 'editing':
      return 'Đang chỉnh sửa'
    case 'recovery':
      return 'Cần phục hồi'
    default:
      return 'Bản nháp'
  }
}

export function matchesHomeFilter(project: ProjectSummaryInfo, filter: HomeFilter): boolean {
  const stage = resolveProjectStage(project)
  if (filter === 'all') return true
  if (filter === 'exported') return stage === 'exported'
  if (filter === 'recovery') return stage === 'recovery'
  return stage === 'editing' || stage === 'translated' || stage === 'voiced' || stage === 'draft'
}

export function countHomeFilterMatches(projects: ProjectSummaryInfo[]): Record<HomeFilter, number> {
  const counts: Record<HomeFilter, number> = {
    all: projects.length,
    editing: 0,
    exported: 0,
    recovery: 0,
  }

  for (const project of projects) {
    const stage = resolveProjectStage(project)
    if (stage === 'exported') counts.exported += 1
    else if (stage === 'recovery') counts.recovery += 1
    else counts.editing += 1
  }

  return counts
}

export function filterAndSortHomeProjects(
  projects: ProjectSummaryInfo[],
  options: {
    query: string
    filter: HomeFilter
    sort: HomeSort
  },
): ProjectSummaryInfo[] {
  const normalizedQuery = options.query.trim().toLocaleLowerCase('vi')
  const filtered = projects.filter((project) => {
    if (!matchesHomeFilter(project, options.filter)) return false
    if (!normalizedQuery) return true
    const nameMatch = project.name.toLocaleLowerCase('vi').includes(normalizedQuery)
    const fileMatch = (project.sourceFileName ?? '').toLocaleLowerCase('vi').includes(normalizedQuery)
    return nameMatch || fileMatch
  })

  return [...filtered].sort((left, right) => {
    if (options.sort === 'name') {
      return left.name.localeCompare(right.name, 'vi')
    }
    if (options.sort === 'duration') {
      const diff = (right.durationSeconds ?? -1) - (left.durationSeconds ?? -1)
      if (diff !== 0) return diff
    }
    const leftTime = Date.parse(left.updatedAtUtc) || 0
    const rightTime = Date.parse(right.updatedAtUtc) || 0
    return options.sort === 'oldest' ? leftTime - rightTime : rightTime - leftTime
  })
}

export function formatResolutionBadge(
  width?: number | null,
  height?: number | null,
): ResolutionBadgeInfo | null {
  if (!width || !height || width <= 0 || height <= 0) return null
  const isPortrait = height > width
  if (isPortrait) {
    const ratio = height / width
    if (Math.abs(ratio - 16 / 9) <= 0.15) return { label: '9:16', isPortrait: true }
    if (Math.abs(ratio - 4 / 3) <= 0.15) return { label: '3:4', isPortrait: true }
  }

  const shortEdge = Math.min(width, height)
  const longEdge = Math.max(width, height)
  if (shortEdge >= 2160 || longEdge >= 3840) return { label: '4K', isPortrait }
  if (shortEdge >= 1440 || longEdge >= 2560) return { label: '2K', isPortrait }
  if (shortEdge >= 1080 || longEdge >= 1920) return { label: '1080p', isPortrait }
  if (shortEdge >= 720 || longEdge >= 1280) return { label: '720p', isPortrait }
  return { label: `${shortEdge}p`, isPortrait }
}

export function formatRelativeTimeVi(isoUtc: string, nowMs = Date.now()): string {
  const parsed = Date.parse(isoUtc)
  if (!Number.isFinite(parsed)) return ''
  const diffSeconds = Math.floor((nowMs - parsed) / 1000)
  if (diffSeconds < 60) return 'Vừa xong'
  const diffMinutes = Math.floor(diffSeconds / 60)
  if (diffMinutes < 60) return `${diffMinutes} phút trước`
  const diffHours = Math.floor(diffMinutes / 60)
  if (diffHours < 24) return `${diffHours} giờ trước`
  const diffDays = Math.floor(diffHours / 24)
  if (diffDays === 1) return 'Hôm qua'
  if (diffDays < 7) return `${diffDays} ngày trước`
  if (diffDays < 30) {
    const weeks = Math.floor(diffDays / 7)
    return `${weeks} tuần trước`
  }

  return new Intl.DateTimeFormat('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  }).format(new Date(parsed))
}

export function formatProjectDuration(seconds?: number | null): string | null {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds) || seconds <= 0) {
    return null
  }

  const rounded = Math.round(seconds)
  const hours = Math.floor(rounded / 3600)
  const minutes = Math.floor((rounded % 3600) / 60)
  const secs = rounded % 60
  if (hours > 0) {
    return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
  }

  return `${String(minutes).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
}
