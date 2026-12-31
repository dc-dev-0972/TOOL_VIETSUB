import { useEffect, useId, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Check, ChevronDown, Search, X } from 'lucide-react'

type IconButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & {
  label: string
  active?: boolean
  size?: 'small' | 'medium'
  children: ReactNode
}

export function IconButton({
  label,
  active = false,
  size = 'medium',
  children,
  className = '',
  ...props
}: IconButtonProps) {
  return (
    <button
      type="button"
      className={`icon-button icon-button--${size} ${active ? 'is-active' : ''} ${className}`}
      aria-label={label}
      title={label}
      {...props}
    >
      {children}
    </button>
  )
}

type SegmentTabProps = {
  active?: boolean
  icon?: ReactNode
  label: string
  onClick?: () => void
}

export function SegmentTab({ active, icon, label, onClick }: SegmentTabProps) {
  return (
    <button
      type="button"
      role="tab"
      className={`segment-tab ${active ? 'is-active' : ''}`}
      aria-selected={active}
      onClick={onClick}
    >
      {icon}
      <span>{label}</span>
    </button>
  )
}

export type OptionPickerOption = {
  value: string
  label: string
  description?: string
  meta?: string
  badge?: string
  icon?: ReactNode
  disabled?: boolean
}

type OptionPickerFieldProps = {
  label: string
  helper?: string
  value: string
  options: OptionPickerOption[]
  disabled?: boolean
  inline?: boolean
  placeholder?: string
  dialogTitle?: string
  dialogDescription?: string
  searchable?: boolean
  searchPlaceholder?: string
  emptyMessage?: string
  onChange: (value: string) => void
}

export function OptionPickerField({
  label,
  helper,
  value,
  options,
  disabled = false,
  inline = false,
  placeholder = 'Chưa chọn',
  dialogTitle = `Chọn ${label.toLocaleLowerCase('vi')}`,
  dialogDescription = 'Chọn một giá trị để tiếp tục cấu hình.',
  searchable = false,
  searchPlaceholder = 'Tìm kiếm...',
  emptyMessage = 'Không có lựa chọn phù hợp.',
  onChange,
}: OptionPickerFieldProps) {
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const triggerRef = useRef<HTMLButtonElement>(null)
  const dialogRef = useRef<HTMLDivElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)
  const optionRefs = useRef<Record<string, HTMLButtonElement | null>>({})
  const restoreFocusRef = useRef<HTMLElement | null>(null)
  const instanceId = useId()
  const dialogId = `option-picker-dialog-${instanceId}`
  const titleId = `${dialogId}-title`
  const descriptionId = `${dialogId}-description`
  const selectedOption = options.find((option) => option.value === value)
  const normalizedQuery = query.trim().toLocaleLowerCase('vi')
  const visibleOptions = options.filter((option) => {
    if (!normalizedQuery) return true
    return [option.label, option.description, option.meta, option.badge]
      .filter(Boolean)
      .some((text) => text!.toLocaleLowerCase('vi').includes(normalizedQuery))
  })

  const close = () => {
    setOpen(false)
    setQuery('')
  }

  const openPicker = () => {
    if (disabled) return
    restoreFocusRef.current = document.activeElement as HTMLElement | null
    setOpen(true)
  }

  useEffect(() => {
    if (!open) return undefined

    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'

    const focusableElements = () => Array.from(
      dialogRef.current?.querySelectorAll<HTMLElement>('[data-picker-focusable="true"]') ?? [],
    ).filter((element) => !element.hasAttribute('disabled'))

    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault()
        close()
        return
      }
      if (event.key !== 'Tab') return
      const focusable = focusableElements()
      if (focusable.length === 0) return
      const first = focusable[0]
      const last = focusable[focusable.length - 1]
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault()
        last.focus()
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault()
        first.focus()
      }
    }

    document.addEventListener('keydown', onKeyDown)
    const frame = window.requestAnimationFrame(() => {
      if (searchable) {
        searchRef.current?.focus()
      } else if (selectedOption && !selectedOption.disabled) {
        optionRefs.current[selectedOption.value]?.focus()
      } else {
        dialogRef.current?.focus()
      }
    })

    return () => {
      window.cancelAnimationFrame(frame)
      document.removeEventListener('keydown', onKeyDown)
      document.body.style.overflow = previousOverflow
      restoreFocusRef.current?.focus()
    }
  }, [open, searchable, selectedOption?.value])

  const focusOption = (optionValue: string) => {
    optionRefs.current[optionValue]?.focus()
  }

  const handleOptionKeyDown = (event: React.KeyboardEvent<HTMLButtonElement>, optionValue: string) => {
    if (!['ArrowDown', 'ArrowRight', 'ArrowUp', 'ArrowLeft', 'Home', 'End'].includes(event.key)) return
    const enabledOptions = visibleOptions.filter((option) => !option.disabled)
    const currentIndex = enabledOptions.findIndex((option) => option.value === optionValue)
    if (currentIndex < 0) return
    event.preventDefault()
    if (event.key === 'Home') {
      focusOption(enabledOptions[0].value)
      return
    }
    if (event.key === 'End') {
      focusOption(enabledOptions[enabledOptions.length - 1].value)
      return
    }
    const nextIndex = event.key === 'ArrowDown' || event.key === 'ArrowRight'
      ? (currentIndex + 1) % enabledOptions.length
      : (currentIndex - 1 + enabledOptions.length) % enabledOptions.length
    focusOption(enabledOptions[nextIndex].value)
  }

  return (
    <div className={`field-group${inline ? ' field-group--inline' : ''}`}>
      <span className="field-label">{label}</span>
      <span className="option-picker-shell">
        <button
          ref={triggerRef}
          type="button"
          className={`option-picker-trigger${open ? ' is-open' : ''}`}
          disabled={disabled}
          aria-label={label}
          aria-haspopup="dialog"
          aria-expanded={open}
          aria-controls={open ? dialogId : undefined}
          onClick={openPicker}
        >
          <span>{selectedOption?.label ?? value ?? placeholder}</span>
          <ChevronDown size={15} aria-hidden="true" />
        </button>
      </span>
      {helper ? <span className="field-helper">{helper}</span> : null}
      {open ? createPortal(
        <div
          className="option-picker-overlay"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) close()
          }}
        >
          <div
            ref={dialogRef}
            id={dialogId}
            className="option-picker-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby={titleId}
            aria-describedby={descriptionId}
            tabIndex={-1}
            onMouseDown={(event) => event.stopPropagation()}
          >
            <header className="option-picker-dialog__header">
              <div>
                <span className="option-picker-dialog__eyebrow">TÙY CHỌN</span>
                <h2 id={titleId}>{dialogTitle}</h2>
                <p id={descriptionId}>{dialogDescription}</p>
              </div>
              <button
                type="button"
                className="option-picker-dialog__close"
                aria-label="Đóng lựa chọn"
                title="Đóng"
                data-picker-focusable="true"
                onClick={close}
              >
                <X size={17} />
              </button>
            </header>

            {searchable ? (
              <label className="option-picker-dialog__search">
                <Search size={15} aria-hidden="true" />
                <input
                  ref={searchRef}
                  type="search"
                  value={query}
                  placeholder={searchPlaceholder}
                  aria-label={searchPlaceholder}
                  data-picker-focusable="true"
                  onChange={(event) => setQuery(event.target.value)}
                />
              </label>
            ) : null}

            <div className="option-picker-dialog__options" role="radiogroup" aria-label={label}>
              {visibleOptions.length ? visibleOptions.map((option) => (
                <button
                  key={option.value}
                  ref={(element) => { optionRefs.current[option.value] = element }}
                  type="button"
                  role="radio"
                  aria-checked={option.value === value}
                  className={`option-picker-dialog__option${option.value === value ? ' is-selected' : ''}`}
                  disabled={option.disabled}
                  data-picker-focusable="true"
                  onClick={() => {
                    onChange(option.value)
                    close()
                  }}
                  onKeyDown={(event) => handleOptionKeyDown(event, option.value)}
                >
                  {option.icon ? <span className="option-picker-dialog__option-icon">{option.icon}</span> : null}
                  <span className="option-picker-dialog__option-copy">
                    <strong>{option.label}</strong>
                    {option.description ? <small>{option.description}</small> : null}
                    {option.meta ? <span>{option.meta}</span> : null}
                  </span>
                  {option.badge ? <em>{option.badge}</em> : null}
                  {option.value === value ? <Check className="option-picker-dialog__option-check" size={16} /> : null}
                </button>
              )) : (
                <div className="option-picker-dialog__empty">{emptyMessage}</div>
              )}
            </div>
          </div>
        </div>,
        document.body,
      ) : null}
    </div>
  )
}

type ToggleProps = {
  checked: boolean
  label: string
  description?: string
  icon?: ReactNode
  disabled?: boolean
  onChange: (checked: boolean) => void
}

export function Toggle({
  checked,
  label,
  description,
  icon,
  disabled = false,
  onChange,
}: ToggleProps) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      className="toggle-row"
      disabled={disabled}
      onClick={() => onChange(!checked)}
    >
      <span className="toggle-copy">
        {icon ? <span className="toggle-icon">{icon}</span> : null}
        <span>
          <strong>{label}</strong>
          {description ? <small>{description}</small> : null}
        </span>
      </span>
      <span className={`switch ${checked ? 'is-checked' : ''}`} aria-hidden="true">
        <span className="switch-thumb">{checked ? <Check size={10} /> : null}</span>
      </span>
    </button>
  )
}

type SectionCardProps = {
  title: string
  icon: ReactNode
  collapsed: boolean
  onToggle: () => void
  children: ReactNode
  badge?: string
  summary?: ReactNode
  headerControl?: ReactNode
}

export function SectionCard({
  title,
  icon,
  collapsed,
  onToggle,
  children,
  badge,
  summary,
  headerControl,
}: SectionCardProps) {
  return (
    <section className={`section-card ${collapsed ? 'is-collapsed' : ''}`}>
      <div className="section-card__header-row">
        <button
          type="button"
          className="section-card__header"
          onClick={onToggle}
          aria-expanded={!collapsed}
        >
          <span className="section-card__title">
            {icon}
            <span>{title}</span>
            {badge ? <span className="mini-badge">{badge}</span> : null}
          </span>
          {summary ? <span className="section-card__summary">{summary}</span> : null}
          {!headerControl ? <ChevronDown size={15} className="section-card__chevron" aria-hidden="true" /> : null}
        </button>
        {headerControl ? <div className="section-card__aside">{headerControl}</div> : null}
      </div>
      {!collapsed ? <div className="section-card__body">{children}</div> : null}
    </section>
  )
}

type RangeProps = {
  label: string
  value: number
  min?: number
  max?: number
  step?: number
  suffix?: string
  icon: ReactNode
  disabled?: boolean
  onChange: (value: number) => void
}

export function CompactRange({
  label,
  value,
  min = 0,
  max = 100,
  step = 1,
  suffix = '',
  icon,
  disabled = false,
  onChange,
}: RangeProps) {
  const progress = ((value - min) / (max - min)) * 100

  return (
    <label className="compact-range" title={label}>
      <span className="compact-range__icon">{icon}</span>
      <input
        aria-label={label}
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        disabled={disabled}
        style={{ '--range-progress': `${progress}%` } as React.CSSProperties}
        onChange={(event) => onChange(Number(event.target.value))}
      />
      <output>{value.toFixed(step < 1 ? 1 : 0)}{suffix}</output>
    </label>
  )
}
