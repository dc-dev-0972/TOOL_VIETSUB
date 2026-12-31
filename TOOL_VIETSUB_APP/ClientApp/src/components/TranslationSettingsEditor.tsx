import { useEffect, useState } from 'react'
import { BookOpenText, Save, ShieldCheck, Users } from 'lucide-react'
import type { TranslationSettingsInfo } from '../types'
import { OptionPickerField, Toggle } from './Ui'

type TranslationSettingsEditorProps = {
  settings: TranslationSettingsInfo
  sourceLanguageCode: string
  subtitleCount: number
  disabled?: boolean
  onSave: (settings: TranslationSettingsInfo) => void
}

function defaultModel(
  provider: TranslationSettingsInfo['provider'],
  qualityMode: TranslationSettingsInfo['qualityMode'],
  sourceLanguageCode: string,
) {
  if (provider === 'local') {
    return sourceLanguageCode === 'en' ? 'argos-en-vi' : 'opus-mt-zh-vi-official-v2'
  }
  if (provider === 'openai') {
    if (qualityMode === 'fast') return 'gpt-5.6-luna'
    if (qualityMode === 'high') return 'gpt-5.6-sol'
    return 'gpt-5.6-terra'
  }
  if (provider === 'deepseek') {
    return qualityMode === 'high' ? 'deepseek-v4-pro' : 'deepseek-v4-flash'
  }
  if (provider === 'groq') {
    return qualityMode === 'fast' ? 'openai/gpt-oss-20b' : 'openai/gpt-oss-120b'
  }
  return qualityMode === 'high' ? 'gemini-3.1-pro-preview' : 'gemini-3.6-flash'
}

export function TranslationSettingsEditor({
  settings,
  sourceLanguageCode,
  subtitleCount: _subtitleCount,
  disabled = false,
  onSave,
}: TranslationSettingsEditorProps) {
  const [draft, setDraft] = useState(settings)

  useEffect(() => {
    setDraft(settings)
  }, [settings])

  const update = (patch: Partial<TranslationSettingsInfo>) => {
    setDraft((current) => ({ ...current, ...patch }))
  }

  const chooseProvider = (provider: TranslationSettingsInfo['provider']) => {
    update({
      provider,
      modelId: defaultModel(provider, draft.qualityMode, sourceLanguageCode),
      reviewEnabled: provider === 'groq' ? draft.qualityMode !== 'fast' : draft.reviewEnabled,
    })
  }

  const chooseQuality = (qualityMode: TranslationSettingsInfo['qualityMode']) => {
    update({
      qualityMode,
      modelId: defaultModel(draft.provider, qualityMode, sourceLanguageCode),
      reviewEnabled: draft.provider === 'groq' ? qualityMode !== 'fast' : draft.reviewEnabled,
    })
  }

  const save = () => {
    onSave(draft)
  }

  return (
    <div className="translation-settings">
      <OptionPickerField
        label="Nhà cung cấp"
        value={draft.provider}
        disabled={disabled}
        options={[
          { value: 'local', label: 'Local', badge: 'RIÊNG TƯ' },
          { value: 'openai', label: 'OpenAI', badge: 'CLOUD' },
          { value: 'gemini', label: 'Gemini', badge: 'CLOUD' },
          { value: 'deepseek', label: 'DeepSeek', badge: 'CLOUD' },
          { value: 'groq', label: 'Groq', badge: 'FREE' },
        ]}
        onChange={(value) => chooseProvider(value as TranslationSettingsInfo['provider'])}
      />

      <OptionPickerField
        label="Chất lượng"
        value={draft.qualityMode}
        disabled={disabled || draft.provider === 'local'}
        options={[
          { value: 'fast', label: 'Nhanh' },
          { value: 'balanced', label: 'Cân bằng', badge: 'KHUYẾN NGHỊ' },
          { value: 'high', label: 'Cao' },
        ]}
        onChange={(value) => chooseQuality(value as TranslationSettingsInfo['qualityMode'])}
      />

      <label className="field-group">
        <span className="field-label">Model</span>
        <input
          className="translation-settings__input"
          value={draft.modelId}
          disabled={disabled || draft.provider === 'local'}
          maxLength={120}
          spellCheck={false}
          onChange={(event) => update({ modelId: event.target.value })}
        />
      </label>

      <Toggle
        checked={draft.reviewEnabled}
        disabled={disabled || draft.provider === 'local'}
        label="Kiểm duyệt lượt hai"
        icon={<BookOpenText size={15} />}
        onChange={(reviewEnabled) => update({ reviewEnabled })}
      />

      <Toggle
        checked={draft.fallbackToLocal}
        disabled={disabled || draft.provider === 'local'}
        label="Dự phòng Local"
        icon={<ShieldCheck size={15} />}
        onChange={(fallbackToLocal) => update({ fallbackToLocal })}
      />

      <label className="field-group">
        <span className="field-label">Bối cảnh</span>
        <textarea
          className="translation-settings__textarea"
          value={draft.projectContext}
          disabled={disabled}
          maxLength={4000}
          rows={2}
          placeholder="Chủ đề, bối cảnh..."
          onChange={(event) => update({ projectContext: event.target.value })}
        />
      </label>

      <label className="field-group">
        <span className="field-label"><Users size={12} /> Nhân vật &amp; xưng hô</span>
        <textarea
          className="translation-settings__textarea"
          value={draft.characterInstructions}
          disabled={disabled}
          maxLength={4000}
          rows={2}
          placeholder="speaker_1: Minh (gọi Lan là chị)..."
          onChange={(event) => update({ characterInstructions: event.target.value })}
        />
      </label>

      <label className="field-group">
        <span className="field-label">Phong cách</span>
        <textarea
          className="translation-settings__textarea"
          value={draft.styleInstructions}
          disabled={disabled}
          maxLength={2000}
          rows={2}
          placeholder="Tự nhiên, ngắn gọn..."
          onChange={(event) => update({ styleInstructions: event.target.value })}
        />
      </label>

      <label className="field-group">
        <span className="field-label">Thuật ngữ ({draft.translationMemoryCount})</span>
        <textarea
          className="translation-settings__textarea translation-settings__textarea--glossary"
          value={draft.glossaryText}
          disabled={disabled}
          maxLength={20000}
          rows={3}
          spellCheck={false}
          placeholder={'Xiaomi = Xiaomi\nMaster = Sư phụ'}
          onChange={(event) => update({ glossaryText: event.target.value })}
        />
      </label>

      <div className="translation-settings__actions">
        <button type="button" onClick={save} disabled={disabled || !draft.modelId.trim()}>
          <Save size={13} />
          Lưu
        </button>
      </div>
    </div>
  )
}
