import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { VoiceWorkspace } from './VoiceWorkspace'
import type { AiStorageInfo, VoiceSettingsInfo } from '../types'

const baseStorage: AiStorageInfo = {
  rootPath: 'C:\\Users\\Admin\\AppData\\Local\\TOOL_VIETSUB',
  freeBytes: 8.5 * (1024 ** 3),
  usesLegacyLocation: true,
  recommendedPath: 'D:\\TOOL_VIETSUB_AI',
  pendingMigrationPath: null,
}

const baseVoiceSettings: VoiceSettingsInfo = {
  defaultVoiceId: 'piper:vi-vn-vais1000',
  speakerVoiceIds: {},
  speed: 0,
  timelineMaximumTempo: 1.2,
  timelinePreferredTempo: 1.12,
  timelineMaximumBorrowMilliseconds: 600,
  trimSilenceEnabled: true,
  phraseSynthesisEnabled: true,
  timelineSlowdownEnabled: false,
  fptApiKeyConfigured: false,
  estimatedCharacters: 0,
  voices: [
    {
      voiceId: 'piper:vi-vn-vais1000',
      engine: 'piper',
      displayName: 'VAIS-1000',
      gender: 'Nữ',
      region: 'Việt Nam',
      style: 'Tự nhiên',
      modelVersion: 'medium',
      license: 'CC BY 4.0',
      installed: true,
      isCloud: false,
      requiresInstall: true,
      installState: 'READY',
    },
    {
      voiceId: 'vieneu:minh-duc',
      engine: 'vieneu',
      displayName: 'Minh Đức',
      gender: 'Nam',
      region: 'Bắc',
      style: 'Tin tức',
      modelVersion: '3.2.5',
      license: 'Apache-2.0',
      installed: false,
      isCloud: false,
      requiresInstall: true,
      installState: 'MISSING',
    },
    {
      voiceId: 'fpt:banmai',
      engine: 'fpt',
      displayName: 'Ban Mai',
      gender: 'Nữ',
      region: 'Bắc',
      style: 'Tự nhiên',
      modelVersion: 'v5',
      license: 'FPT.AI Terms',
      installed: false,
      isCloud: true,
      requiresInstall: false,
      installState: 'ONLINE',
    },
  ],
}

describe('VoiceWorkspace', () => {
  it('renders library mode without redundant title, helper copy, or license clutter', () => {
    const html = renderToStaticMarkup(
      <VoiceWorkspace
        mode="library"
        settings={baseVoiceSettings}
        segments={[]}
        busy={false}
        downloadPercent={null}
        downloadMessage={null}
        storage={baseStorage}
        onSave={vi.fn()}
        onSaveFptCredential={vi.fn()}
        onInstall={vi.fn()}
        onSynthesize={vi.fn()}
        onSelectStorage={vi.fn()}
        onResumeStorage={vi.fn()}
        onDiscardPendingStorage={vi.fn()}
      />,
    )

    expect(html).toContain('Vị trí lưu AI local')
    expect(html).toContain('8.5 GB trống')
    expect(html).toContain('Nên chuyển khỏi ổ hệ thống')
    expect(html).toContain('Chọn thư mục')

    expect(html).toContain('VAIS-1000')
    expect(html).toContain('Nữ · Việt Nam · Tự nhiên')
    expect(html).toContain('Minh Đức')
    expect(html).toContain('Nam · Miền Bắc · Tin tức')
    expect(html).toContain('Ban Mai')
    expect(html).toContain('FPT.AI')
    expect(html).toContain('Cài model')

    expect(html).not.toContain('Kho giọng tiếng Việt')
    expect(html).not.toContain('Runtime, model và cache được lưu tại đây.')
    expect(html).not.toContain('Tất cả giọng có sẵn')
    expect(html).not.toContain('Miền Việt Nam')
    expect(html).not.toContain('vv5')
  })

  it('renders voice assignment mode with header action and progress bar when downloading', () => {
    const html = renderToStaticMarkup(
      <VoiceWorkspace
        mode="voice"
        settings={baseVoiceSettings}
        segments={[]}
        busy
        downloadPercent={48}
        downloadMessage="Đang tải VieNeu..."
        storage={baseStorage}
        onSave={vi.fn()}
        onSaveFptCredential={vi.fn()}
        onInstall={vi.fn()}
        onSynthesize={vi.fn()}
        onSelectStorage={vi.fn()}
        onResumeStorage={vi.fn()}
        onDiscardPendingStorage={vi.fn()}
      />,
    )

    expect(html).toContain('Phân vai giọng đọc')
    expect(html).toContain('Tạo giọng còn thiếu')
    expect(html).toContain('Đang tải VieNeu...')
    expect(html).toContain('48%')
    expect(html).toContain('role="progressbar"')
  })
})
