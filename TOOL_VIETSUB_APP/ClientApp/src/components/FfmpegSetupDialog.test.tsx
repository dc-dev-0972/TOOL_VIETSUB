import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { FfmpegSetupDialog } from './FfmpegSetupDialog'
import type { FfmpegInstallProgress, FfmpegRuntimeStatus } from '../types'

const baseStatus: FfmpegRuntimeStatus = {
  state: 'MISSING',
  ready: false,
  managed: false,
  source: 'NONE',
  version: null,
  targetVersion: '9.0.1',
  ffmpegPath: null,
  ffprobePath: null,
  installDirectory: '',
  downloadBytes: 111253802,
  license: 'GPL-3.0',
  sourceUrl: 'https://github.com/FFmpeg/FFmpeg',
}

describe('FfmpegSetupDialog', () => {
  it('renders minimal downloading state without redundant labels or security banners', () => {
    const progress: FfmpegInstallProgress = {
      phase: 'DOWNLOAD',
      percent: 32,
      message: 'Đang tải trực tiếp FFmpeg về máy.',
      bytesProcessed: 35861299,
      totalBytes: 111253802,
    }

    const html = renderToStaticMarkup(
      <FfmpegSetupDialog
        open
        status={baseStatus}
        progress={progress}
        error={null}
        pendingFileName="demo-video.mp4"
        force={false}
        onInstall={vi.fn()}
        onSelectFolder={vi.fn()}
        onCancel={vi.fn()}
      />,
    )

    expect(html).toContain('Cài đặt FFmpeg')
    expect(html).toContain('FFmpeg 9.0.1')
    expect(html).toContain('32%')
    expect(html).toContain('Đang tải...')
    expect(html).toContain('34.2 / 106 MB')
    expect(html).toContain('Chọn bản đã có')
    expect(html).toContain('Hủy tải')
    expect(html).toContain('disabled=""')

    expect(html).not.toContain('SHA-256')
    expect(html).not.toContain('GPL-3.0')
    expect(html).not.toContain('Windows x64')
    expect(html).not.toContain('Server TOOL VIETSUB')
    expect(html).not.toContain('demo-video.mp4')
  })

  it('renders minimal ready-to-install state with install CTA', () => {
    const html = renderToStaticMarkup(
      <FfmpegSetupDialog
        open
        status={baseStatus}
        progress={null}
        error={null}
        pendingFileName={null}
        force={false}
        onInstall={vi.fn()}
        onSelectFolder={vi.fn()}
        onCancel={vi.fn()}
      />,
    )

    expect(html).toContain('Cài đặt FFmpeg')
    expect(html).toContain('FFmpeg 9.0.1')
    expect(html).toContain('106 MB')
    expect(html).toContain('Chọn bản đã có')
    expect(html).toContain('Hủy')
    expect(html).toContain('Tải xuống')
    expect(html).not.toContain('progressbar')
  })

  it('renders error alert and retry button when installation fails', () => {
    const html = renderToStaticMarkup(
      <FfmpegSetupDialog
        open
        status={baseStatus}
        progress={null}
        error="Kết nối bị gián đoạn."
        pendingFileName={null}
        force={false}
        onInstall={vi.fn()}
        onSelectFolder={vi.fn()}
        onCancel={vi.fn()}
      />,
    )

    expect(html).toContain('Kết nối bị gián đoạn.')
    expect(html).toContain('Thử lại')
  })
})
