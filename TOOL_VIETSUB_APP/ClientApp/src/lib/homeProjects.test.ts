import { describe, expect, it } from 'vitest'
import type { ProjectSummaryInfo } from '../types'
import {
  countHomeFilterMatches,
  filterAndSortHomeProjects,
  formatProjectDuration,
  formatRelativeTimeVi,
  formatResolutionBadge,
  getStageLabel,
  resolveProjectStage,
} from './homeProjects'

const sampleProjects: ProjectSummaryInfo[] = [
  {
    projectId: 'p1',
    name: 'Review công nghệ AI 2026',
    status: 'READY',
    updatedAtUtc: '2026-12-22T01:00:00Z',
    needsRecovery: false,
    sourceFileName: 'review-ai.mp4',
    durationSeconds: 522,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'exported',
  },
  {
    projectId: 'p2',
    name: 'Khóa học tiếng Trung · Bài 05',
    status: 'PROCESSING',
    updatedAtUtc: '2026-12-17T08:00:00Z',
    needsRecovery: true,
    sourceFileName: 'tieng-trung-05.mp4',
    durationSeconds: 690,
    videoWidth: 1920,
    videoHeight: 1080,
    workflowStage: 'editing',
  },
  {
    projectId: 'p3',
    name: 'Shorts du lịch Thượng Hải',
    status: 'READY',
    updatedAtUtc: '2026-12-19T12:00:00Z',
    needsRecovery: false,
    sourceFileName: 'thuong-hai-shorts.mp4',
    durationSeconds: 58,
    videoWidth: 1080,
    videoHeight: 1920,
    workflowStage: 'voiced',
  },
]

describe('homeProjects', () => {
  it('prioritizes recovery stage when needsRecovery is true', () => {
    expect(resolveProjectStage(sampleProjects[1])).toBe('recovery')
    expect(getStageLabel('recovery')).toBe('Cần phục hồi')
    expect(resolveProjectStage(sampleProjects[0])).toBe('exported')
    expect(resolveProjectStage(sampleProjects[2])).toBe('voiced')
  })

  it('filters by Vietnamese query and workflow filter', () => {
    const byQuery = filterAndSortHomeProjects(sampleProjects, {
      query: 'thượng hải',
      filter: 'all',
      sort: 'newest',
    })
    expect(byQuery.map((item) => item.projectId)).toEqual(['p3'])

    const editing = filterAndSortHomeProjects(sampleProjects, {
      query: '',
      filter: 'editing',
      sort: 'newest',
    })
    expect(editing.map((item) => item.projectId)).toEqual(['p3'])

    const exported = filterAndSortHomeProjects(sampleProjects, {
      query: '',
      filter: 'exported',
      sort: 'newest',
    })
    expect(exported.map((item) => item.projectId)).toEqual(['p1'])

    expect(countHomeFilterMatches(sampleProjects)).toEqual({
      all: 3,
      editing: 1,
      exported: 1,
      recovery: 1,
    })
  })

  it('sorts projects by newest, oldest, name, and duration', () => {
    expect(
      filterAndSortHomeProjects(sampleProjects, { query: '', filter: 'all', sort: 'newest' })
        .map((item) => item.projectId),
    ).toEqual(['p1', 'p3', 'p2'])

    expect(
      filterAndSortHomeProjects(sampleProjects, { query: '', filter: 'all', sort: 'oldest' })
        .map((item) => item.projectId),
    ).toEqual(['p2', 'p3', 'p1'])

    expect(
      filterAndSortHomeProjects(sampleProjects, { query: '', filter: 'all', sort: 'duration' })
        .map((item) => item.projectId),
    ).toEqual(['p2', 'p1', 'p3'])

    expect(
      filterAndSortHomeProjects(sampleProjects, { query: '', filter: 'all', sort: 'name' })
        .map((item) => item.projectId),
    ).toEqual(['p2', 'p1', 'p3'])
  })

  it('formats resolution badges for 4K, 1080p, 720p, and 9:16 portrait videos', () => {
    expect(formatResolutionBadge(3840, 2160)).toEqual({ label: '4K', isPortrait: false })
    expect(formatResolutionBadge(1920, 1080)).toEqual({ label: '1080p', isPortrait: false })
    expect(formatResolutionBadge(1280, 720)).toEqual({ label: '720p', isPortrait: false })
    expect(formatResolutionBadge(1080, 1920)).toEqual({ label: '9:16', isPortrait: true })
    expect(formatResolutionBadge(null, null)).toBeNull()
  })

  it('formats relative Vietnamese timestamps and durations cleanly', () => {
    const now = Date.parse('2026-12-22T03:00:00Z')
    expect(formatRelativeTimeVi('2026-12-22T02:59:30Z', now)).toBe('Vừa xong')
    expect(formatRelativeTimeVi('2026-12-22T01:00:00Z', now)).toBe('2 giờ trước')
    expect(formatRelativeTimeVi('2026-12-21T03:00:00Z', now)).toBe('Hôm qua')
    expect(formatRelativeTimeVi('2026-12-19T03:00:00Z', now)).toBe('3 ngày trước')
    expect(formatRelativeTimeVi('2026-12-10T03:00:00Z', now)).toBe('1 tuần trước')

    expect(formatProjectDuration(58)).toBe('00:58')
    expect(formatProjectDuration(522)).toBe('08:42')
    expect(formatProjectDuration(3665)).toBe('01:01:05')
    expect(formatProjectDuration(0)).toBeNull()
  })
})
