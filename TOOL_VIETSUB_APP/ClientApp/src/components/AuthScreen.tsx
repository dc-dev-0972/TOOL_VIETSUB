import {
  ClipboardEvent,
  CSSProperties,
  FormEvent,
  KeyboardEvent,
  useEffect,
  useRef,
  useState,
} from 'react'
import {
  ArrowLeft,
  ArrowRight,
  Clock3,
  Eye,
  EyeOff,
  LoaderCircle,
  LockKeyhole,
  Mail,
  RefreshCw,
  UserRound,
} from 'lucide-react'
import { hasNativeHost, postToHost } from '../lib/host'
import type { ThemeMode } from '../lib/theme'
import type { AuthState, RegistrationState } from '../types'
import { BrandMark } from './BrandMark'
import {
  CloseControlIcon,
  MaximizeRestoreControlIcon,
  MinimizeControlIcon,
  ThemeMorphIcon,
} from './WindowControlIcons'

type AuthMode = 'login' | 'register'
type AuthViewKey = 'loading' | 'login' | 'register' | 'otp'
type AuthTransitionDirection = 'initial' | 'forward' | 'backward'

type AuthScreenProps = {
  authState: AuthState
  registrationState: RegistrationState
  initialMode: AuthMode
  maximized: boolean
  theme: ThemeMode
  onToggleTheme: () => void
  onLogin: (email: string, password: string) => void
  onRegister: (displayName: string, email: string, password: string) => void
  onVerifyOtp: (challengeId: string, otp: string) => void
  onResendOtp: (challengeId: string) => void
  onResetRegistration: () => void
  onRetry: () => void
  onClearError?: () => void
}

const emptyOtp = ['', '', '', '', '', '']

const viewOrder: Record<AuthViewKey, number> = {
  loading: 0,
  login: 1,
  register: 2,
  otp: 3,
}

function formatCountdown(totalSeconds: number) {
  const minutes = Math.floor(totalSeconds / 60)
  const seconds = totalSeconds % 60
  return `${minutes}:${seconds.toString().padStart(2, '0')}`
}

export function AuthScreen({
  authState,
  registrationState,
  initialMode,
  maximized,
  theme,
  onToggleTheme,
  onLogin,
  onRegister,
  onVerifyOtp,
  onResendOtp,
  onResetRegistration,
  onRetry,
  onClearError,
}: AuthScreenProps) {
  const [mode, setMode] = useState<AuthMode>(initialMode)
  const [email, setEmail] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [showConfirmPassword, setShowConfirmPassword] = useState(false)
  const [otpDigits, setOtpDigits] = useState<string[]>(emptyOtp)
  const [localError, setLocalError] = useState<string | null>(null)
  const [serverErrorDismissed, setServerErrorDismissed] = useState(false)
  const [now, setNow] = useState(Date.now())
  const [themePulse, setThemePulse] = useState(false)
  const [windowMorphing, setWindowMorphing] = useState(false)
  const otpRefs = useRef<Array<HTMLInputElement | null>>([])
  const contentRef = useRef<HTMLDivElement | null>(null)
  const hasSyncedInitialLayoutRef = useRef(false)
  const lastSentLayoutRef = useRef<{ width: number, height: number } | null>(null)
  const prevMaximizedRef = useRef(maximized)
  const themePulseTimerRef = useRef<number | null>(null)
  const windowMorphTimerRef = useRef<number | null>(null)

  const challenge = registrationState.challenge
  const isLoginLoading = mode === 'login' && authState.status === 'loading'
  const viewKey: AuthViewKey = isLoginLoading ? 'loading' : challenge ? 'otp' : mode

  const prevViewKeyRef = useRef<AuthViewKey>(viewKey)
  const transitionDirectionRef = useRef<AuthTransitionDirection>('initial')
  if (prevViewKeyRef.current !== viewKey) {
    transitionDirectionRef.current = viewOrder[viewKey] >= viewOrder[prevViewKeyRef.current]
      ? 'forward'
      : 'backward'
    prevViewKeyRef.current = viewKey
  }
  const transitionDirection = transitionDirectionRef.current

  const serverError = registrationState.errorMessage
    ?? (mode === 'login' ? authState.errorMessage : null)
  const visibleError = localError ?? (serverErrorDismissed ? null : serverError)
  const busyLabel = registrationState.operation === 'verify'
    ? 'Đang xác minh...'
    : registrationState.operation === 'resend'
      ? 'Đang gửi lại...'
      : 'Đang gửi mã...'

  useEffect(() => {
    if (authState.errorMessage || registrationState.errorMessage) {
      setServerErrorDismissed(false)
    }
  }, [authState, registrationState])

  const dismissError = () => {
    if (localError !== null) {
      setLocalError(null)
    }
    if (serverError) {
      setServerErrorDismissed(true)
      onClearError?.()
    }
  }

  useEffect(() => {
    if (!challenge) return
    setOtpDigits(emptyOtp)
    setLocalError(null)
    setNow(Date.now())
    window.setTimeout(() => otpRefs.current[0]?.focus(), 120)
  }, [challenge?.challengeId])

  useEffect(() => {
    if (!challenge) return
    const timer = window.setInterval(() => setNow(Date.now()), 1_000)
    return () => window.clearInterval(timer)
  }, [challenge])

  useEffect(() => {
    if (prevMaximizedRef.current === maximized) return
    prevMaximizedRef.current = maximized
    if (!maximized) {
      // Allow immediate re-sync of the active form's natural compact size after restoring.
      lastSentLayoutRef.current = null
    }
    setWindowMorphing(true)
    if (windowMorphTimerRef.current !== null) {
      window.clearTimeout(windowMorphTimerRef.current)
    }
    windowMorphTimerRef.current = window.setTimeout(() => {
      setWindowMorphing(false)
      windowMorphTimerRef.current = null
    }, 320)
  }, [maximized])

  useEffect(() => () => {
    if (themePulseTimerRef.current !== null) window.clearTimeout(themePulseTimerRef.current)
    if (windowMorphTimerRef.current !== null) window.clearTimeout(windowMorphTimerRef.current)
  }, [])

  // Sync compact native WinForms window size cleanly with the active form's natural height.
  // Uses offsetHeight so CSS transform entrance animations never cause resize feedback jitter.
  useEffect(() => {
    if (!hasNativeHost() || maximized) return

    const preferredWidth = challenge ? 356 : mode === 'register' ? 368 : 348
    const syncCompactSize = () => {
      const content = contentRef.current
      // Account for card vertical padding (14px top + 16px bottom + 2px border)
      const measuredHeight = content ? Math.ceil(content.offsetHeight + 32) : 0
      const fallbackHeight = challenge ? 304 : mode === 'register' ? 334 : 280
      const targetHeight = Math.max(248, Math.min(520, measuredHeight || fallbackHeight))
      const previous = lastSentLayoutRef.current
      if (previous && previous.width === preferredWidth && Math.abs(previous.height - targetHeight) < 2) {
        return
      }

      const shouldAnimate = hasSyncedInitialLayoutRef.current
      hasSyncedInitialLayoutRef.current = true
      lastSentLayoutRef.current = { width: preferredWidth, height: targetHeight }

      postToHost('window:layout', {
        mode: 'auth',
        width: preferredWidth,
        height: targetHeight,
        animate: shouldAnimate,
      })
    }

    const frame = window.requestAnimationFrame(syncCompactSize)
    const content = contentRef.current
    if (!content || typeof ResizeObserver === 'undefined') {
      return () => window.cancelAnimationFrame(frame)
    }

    const observer = new ResizeObserver(() => {
      syncCompactSize()
    })
    observer.observe(content)

    return () => {
      window.cancelAnimationFrame(frame)
      observer.disconnect()
    }
  }, [mode, challenge?.challengeId, isLoginLoading, Boolean(visibleError), authState.status, maximized])

  const expiresIn = challenge
    ? Math.max(0, Math.ceil((new Date(challenge.expiresAtUtc).getTime() - now) / 1_000))
    : 0
  const resendIn = challenge
    ? Math.max(0, Math.ceil((new Date(challenge.resendAtUtc).getTime() - now) / 1_000))
    : 0

  const handleToggleTheme = () => {
    setThemePulse(true)
    if (themePulseTimerRef.current !== null) {
      window.clearTimeout(themePulseTimerRef.current)
    }
    themePulseTimerRef.current = window.setTimeout(() => {
      setThemePulse(false)
      themePulseTimerRef.current = null
    }, 420)
    onToggleTheme()
  }

  const switchMode = (nextMode: AuthMode) => {
    setMode(nextMode)
    setLocalError(null)
    setServerErrorDismissed(false)
    onClearError?.()
    if (nextMode === 'login') onResetRegistration()
  }

  const submitLogin = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const normalizedEmail = email.trim()
    if (!normalizedEmail || !normalizedEmail.includes('@')) {
      setLocalError('Hãy nhập địa chỉ email hợp lệ.')
      return
    }
    if (password.length < 8) {
      setLocalError('Mật khẩu phải có ít nhất 8 ký tự.')
      return
    }

    setLocalError(null)
    setServerErrorDismissed(false)
    onLogin(normalizedEmail, password)
  }

  const submitRegistration = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const normalizedName = displayName.trim()
    const normalizedEmail = email.trim()
    if (normalizedName.length < 2) {
      setLocalError('Họ tên phải có ít nhất 2 ký tự.')
      return
    }
    if (!normalizedEmail || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(normalizedEmail)) {
      setLocalError('Hãy nhập địa chỉ email hợp lệ.')
      return
    }
    if (password.length < 8) {
      setLocalError('Mật khẩu phải có ít nhất 8 ký tự.')
      return
    }
    if (password !== confirmPassword) {
      setLocalError('Mật khẩu xác nhận chưa trùng khớp.')
      return
    }

    setLocalError(null)
    setServerErrorDismissed(false)
    onRegister(normalizedName, normalizedEmail, password)
  }

  const setOtpFrom = (startIndex: number, value: string) => {
    dismissError()
    const numbers = value.replace(/\D/g, '').slice(0, 6 - startIndex).split('')
    if (numbers.length === 0) {
      setOtpDigits((current) => current.map((digit, index) => index === startIndex ? '' : digit))
      return
    }

    setOtpDigits((current) => {
      const next = [...current]
      numbers.forEach((number, offset) => { next[startIndex + offset] = number })
      return next
    })
    otpRefs.current[Math.min(startIndex + numbers.length, 5)]?.focus()
  }

  const handleOtpKeyDown = (index: number, event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Backspace' && !otpDigits[index] && index > 0) {
      otpRefs.current[index - 1]?.focus()
    }
    if (event.key === 'ArrowLeft' && index > 0) otpRefs.current[index - 1]?.focus()
    if (event.key === 'ArrowRight' && index < 5) otpRefs.current[index + 1]?.focus()
  }

  const handleOtpPaste = (event: ClipboardEvent<HTMLInputElement>) => {
    event.preventDefault()
    setOtpFrom(0, event.clipboardData.getData('text'))
  }

  const submitOtp = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!challenge) return
    const otp = otpDigits.join('')
    if (expiresIn === 0) {
      setLocalError('Mã OTP đã hết hạn. Hãy bắt đầu đăng ký lại.')
      return
    }
    if (otp.length !== 6) {
      setLocalError('Hãy nhập đủ 6 chữ số trong email.')
      return
    }

    setLocalError(null)
    setServerErrorDismissed(false)
    onVerifyOtp(challenge.challengeId, otp)
  }

  const viewAriaLabel = challenge
    ? 'Xác minh mã OTP TOOL VIETSUB'
    : mode === 'register'
      ? 'Đăng ký TOOL VIETSUB'
      : 'Đăng nhập TOOL VIETSUB'

  return (
    <div
      className={`auth-lg-shell ${maximized ? 'is-maximized' : ''} ${theme === 'dark' ? 'is-dark' : 'is-light'}`}
      data-auth-theme={theme}
    >
      <div className="auth-lg-stage-layer auth-lg-stage-layer--dark" aria-hidden="true" />
      <div className="auth-lg-stage-layer auth-lg-stage-layer--light" aria-hidden="true" />

      <section
        className={`auth-lg-card auth-lg-card--${challenge ? 'otp' : mode} ${windowMorphing ? 'is-window-morphing' : ''}`}
        aria-label={viewAriaLabel}
      >
        <div className="auth-lg-surface auth-lg-surface--dark" aria-hidden="true" />
        <div className="auth-lg-surface auth-lg-surface--light" aria-hidden="true" />
        <AuthGlassWaves theme={theme} />

        <div ref={contentRef} className="auth-lg-content">
          <header className="auth-lg-topbar">
            <div className="auth-lg-brand">
              <BrandMark size={26} variant="glass-orb" theme={theme} />
              <strong>TOOL VIETSUB</strong>
            </div>

            <div
              className="auth-lg-drag"
              onPointerDown={() => postToHost('window:drag')}
              onDoubleClick={() => postToHost('window:maximize')}
              aria-hidden="true"
            />

            <div className="auth-lg-controls">
              <button
                type="button"
                className={`auth-lg-theme-btn ${themePulse ? 'is-pulsing' : ''}`}
                aria-label={theme === 'dark' ? 'Chuyển sang chế độ sáng' : 'Chuyển sang chế độ tối'}
                title={theme === 'dark' ? 'Chế độ sáng' : 'Chế độ tối'}
                onClick={handleToggleTheme}
              >
                <ThemeMorphIcon theme={theme} size={14} />
              </button>

              <div className="auth-lg-win-pill" role="group" aria-label="Điều khiển cửa sổ">
                <button
                  type="button"
                  className="is-minimize"
                  aria-label="Thu nhỏ cửa sổ"
                  title="Thu nhỏ"
                  onClick={() => postToHost('window:minimize')}
                >
                  <MinimizeControlIcon size={11.5} />
                </button>
                <button
                  type="button"
                  className={`is-maximize ${maximized ? 'is-maximized' : ''}`}
                  aria-label={maximized ? 'Khôi phục cửa sổ' : 'Phóng to cửa sổ'}
                  title={maximized ? 'Khôi phục' : 'Phóng to'}
                  onClick={() => postToHost('window:maximize')}
                >
                  <MaximizeRestoreControlIcon maximized={maximized} size={11.2} />
                </button>
                <button
                  type="button"
                  className="is-close"
                  aria-label="Đóng ứng dụng"
                  title="Đóng"
                  onClick={() => postToHost('window:close')}
                >
                  <CloseControlIcon size={11.2} />
                </button>
              </div>
            </div>
          </header>

          <div className="auth-lg-body">
            <div key={viewKey} className={`auth-lg-view auth-lg-view--${transitionDirection}`}>
              {isLoginLoading ? (
                <div className="auth-lg-loading" role="status">
                  <LoaderCircle size={24} className="spin" />
                  <strong>Đang kiểm tra phiên đăng nhập...</strong>
                </div>
              ) : challenge ? (
                <form className="auth-lg-form auth-lg-form--otp" onSubmit={submitOtp} noValidate>
                  <p className="auth-lg-otp-note auth-lg-stagger" style={{ '--stagger': 0 } as CSSProperties}>
                    Nhập mã 6 số gửi tới <strong>{challenge.maskedEmail}</strong>
                  </p>

                  {visibleError ? <AuthAlert title="Chưa thể xác minh" message={visibleError} /> : null}

                  <div
                    className="auth-lg-otp-grid auth-lg-stagger"
                    style={{ '--stagger': 1 } as CSSProperties}
                    role="group"
                    aria-label="Mã OTP gồm 6 chữ số"
                  >
                    {otpDigits.map((digit, index) => (
                      <input
                        key={index}
                        ref={(element) => { otpRefs.current[index] = element }}
                        type="text"
                        inputMode="numeric"
                        autoComplete={index === 0 ? 'one-time-code' : 'off'}
                        maxLength={1}
                        value={digit}
                        aria-label={`Chữ số OTP ${index + 1}`}
                        disabled={registrationState.busy}
                        onFocus={(event) => {
                          dismissError()
                          event.currentTarget.select()
                        }}
                        onClick={dismissError}
                        onChange={(event) => setOtpFrom(index, event.target.value)}
                        onKeyDown={(event) => handleOtpKeyDown(index, event)}
                        onPaste={handleOtpPaste}
                      />
                    ))}
                  </div>

                  <div
                    className={`auth-lg-otp-expiry auth-lg-stagger ${expiresIn === 0 ? 'is-expired' : ''}`}
                    style={{ '--stagger': 2 } as CSSProperties}
                  >
                    <Clock3 size={13.5} />
                    {expiresIn > 0
                      ? <>Mã còn hiệu lực <strong>{formatCountdown(expiresIn)}</strong></>
                      : <strong>Mã OTP đã hết hạn</strong>}
                  </div>

                  <button
                    className="auth-lg-submit auth-lg-stagger"
                    style={{ '--stagger': 3 } as CSSProperties}
                    type="submit"
                    disabled={registrationState.busy || expiresIn === 0}
                  >
                    <span className="auth-lg-submit-bg" aria-hidden="true" />
                    <span className="auth-lg-submit-label">{registrationState.busy ? busyLabel : 'Xác nhận'}</span>
                    {registrationState.busy
                      ? <LoaderCircle size={14.5} className="spin" />
                      : <ArrowRight size={15} strokeWidth={1.85} className="auth-lg-submit-arrow" />}
                  </button>

                  <div className="auth-lg-otp-actions auth-lg-stagger" style={{ '--stagger': 4 } as CSSProperties}>
                    <button
                      type="button"
                      disabled={registrationState.busy || resendIn > 0 || challenge.resendsRemaining <= 0}
                      onClick={() => {
                        setLocalError(null)
                        setServerErrorDismissed(false)
                        onResendOtp(challenge.challengeId)
                      }}
                    >
                      <RefreshCw size={12.5} />
                      {resendIn > 0
                        ? `Gửi lại (${resendIn}s)`
                        : challenge.resendsRemaining > 0
                          ? `Gửi lại OTP (${challenge.resendsRemaining})`
                          : 'Hết lượt gửi lại'}
                    </button>
                    <button type="button" disabled={registrationState.busy} onClick={onResetRegistration}>
                      <ArrowLeft size={12.5} />
                      Đổi email
                    </button>
                  </div>
                </form>
              ) : mode === 'login' ? (
                <form className="auth-lg-form auth-lg-form--login" onSubmit={submitLogin} noValidate>
                  {visibleError ? <AuthAlert title="Chưa thể đăng nhập" message={visibleError} /> : null}

                  <AuthEmailField
                    email={email}
                    staggerIndex={0}
                    onInteract={dismissError}
                    onChange={(value) => {
                      dismissError()
                      setEmail(value)
                    }}
                  />
                  <AuthPasswordField
                    password={password}
                    showPassword={showPassword}
                    autoComplete="current-password"
                    staggerIndex={1}
                    onInteract={dismissError}
                    onChange={(value) => {
                      dismissError()
                      setPassword(value)
                    }}
                    onToggle={() => setShowPassword((value) => !value)}
                  />

                  <button
                    className="auth-lg-submit auth-lg-stagger"
                    style={{ '--stagger': 2 } as CSSProperties}
                    type="submit"
                  >
                    <span className="auth-lg-submit-bg" aria-hidden="true" />
                    <span className="auth-lg-submit-label">Đăng nhập</span>
                    <ArrowRight size={15} strokeWidth={1.85} className="auth-lg-submit-arrow" />
                  </button>

                  {authState.status === 'error' ? (
                    <button
                      className="auth-lg-retry auth-lg-stagger"
                      style={{ '--stagger': 3 } as CSSProperties}
                      type="button"
                      onClick={() => {
                        setLocalError(null)
                        setServerErrorDismissed(false)
                        onRetry()
                      }}
                    >
                      <RefreshCw size={13.5} />
                      <span>Thử kết nối lại</span>
                    </button>
                  ) : null}

                  <p className="auth-lg-footer auth-lg-stagger" style={{ '--stagger': 3 } as CSSProperties}>
                    <span>Chưa có tài khoản?</span>
                    <button type="button" onClick={() => switchMode('register')}>Đăng ký</button>
                  </p>
                </form>
              ) : (
                <form className="auth-lg-form auth-lg-form--register" onSubmit={submitRegistration} noValidate>
                  {visibleError ? <AuthAlert title="Chưa thể đăng ký" message={visibleError} /> : null}

                  <label className="auth-lg-field auth-lg-stagger" style={{ '--stagger': 0 } as CSSProperties}>
                    <span>Họ và tên</span>
                    <div className="auth-lg-input-wrap">
                      <UserRound size={14.5} strokeWidth={1.55} className="auth-lg-field-icon" aria-hidden="true" />
                      <input
                        type="text"
                        autoComplete="name"
                        value={displayName}
                        placeholder="Nguyễn Văn A"
                        disabled={registrationState.busy}
                        onFocus={dismissError}
                        onClick={dismissError}
                        onChange={(event) => {
                          dismissError()
                          setDisplayName(event.target.value)
                        }}
                      />
                    </div>
                  </label>

                  <AuthEmailField
                    email={email}
                    disabled={registrationState.busy}
                    staggerIndex={1}
                    onInteract={dismissError}
                    onChange={(value) => {
                      dismissError()
                      setEmail(value)
                    }}
                  />

                  <div className="auth-lg-field-row auth-lg-stagger" style={{ '--stagger': 2 } as CSSProperties}>
                    <AuthPasswordField
                      label="Mật khẩu"
                      password={password}
                      showPassword={showPassword}
                      autoComplete="new-password"
                      disabled={registrationState.busy}
                      onInteract={dismissError}
                      onChange={(value) => {
                        dismissError()
                        setPassword(value)
                      }}
                      onToggle={() => setShowPassword((value) => !value)}
                    />
                    <AuthPasswordField
                      label="Xác nhận"
                      password={confirmPassword}
                      showPassword={showConfirmPassword}
                      autoComplete="new-password"
                      disabled={registrationState.busy}
                      onInteract={dismissError}
                      onChange={(value) => {
                        dismissError()
                        setConfirmPassword(value)
                      }}
                      onToggle={() => setShowConfirmPassword((value) => !value)}
                    />
                  </div>

                  <button
                    className="auth-lg-submit auth-lg-stagger"
                    style={{ '--stagger': 3 } as CSSProperties}
                    type="submit"
                    disabled={registrationState.busy}
                  >
                    <span className="auth-lg-submit-bg" aria-hidden="true" />
                    <span className="auth-lg-submit-label">{registrationState.busy ? busyLabel : 'Đăng ký'}</span>
                    {registrationState.busy
                      ? <LoaderCircle size={14.5} className="spin" />
                      : <ArrowRight size={15} strokeWidth={1.85} className="auth-lg-submit-arrow" />}
                  </button>

                  <p className="auth-lg-footer auth-lg-stagger" style={{ '--stagger': 4 } as CSSProperties}>
                    <span>Đã có tài khoản?</span>
                    <button type="button" disabled={registrationState.busy} onClick={() => switchMode('login')}>
                      Đăng nhập
                    </button>
                  </p>
                </form>
              )}
            </div>
          </div>
        </div>
      </section>
    </div>
  )
}

function AuthGlassWaves({ theme }: { theme: ThemeMode }) {
  const isDark = theme === 'dark'

  return (
    <div className={`auth-lg-waves-stack ${isDark ? 'is-dark' : 'is-light'}`} aria-hidden="true">
      <svg
        className={`auth-lg-waves auth-lg-waves--dark ${isDark ? 'is-active' : ''}`}
        viewBox="0 0 420 420"
        preserveAspectRatio="none"
      >
        <defs>
          <linearGradient id="auth-dk-silk-1" x1="8%" y1="78%" x2="96%" y2="18%">
            <stop offset="0%" stopColor="#144457" stopOpacity="0.16" />
            <stop offset="46%" stopColor="#358DA3" stopOpacity="0.52" />
            <stop offset="78%" stopColor="#5EC4D8" stopOpacity="0.44" />
            <stop offset="100%" stopColor="#1E5D72" stopOpacity="0.18" />
          </linearGradient>
          <linearGradient id="auth-dk-silk-2" x1="0%" y1="62%" x2="100%" y2="78%">
            <stop offset="0%" stopColor="#48BBD0" stopOpacity="0.34" />
            <stop offset="52%" stopColor="#1F6D82" stopOpacity="0.32" />
            <stop offset="100%" stopColor="#123847" stopOpacity="0.12" />
          </linearGradient>
          <radialGradient id="auth-dk-cta-bloom" cx="50%" cy="76%" r="44%">
            <stop offset="0%" stopColor="#3CD9EC" stopOpacity="0.24" />
            <stop offset="62%" stopColor="#1A7D94" stopOpacity="0.12" />
            <stop offset="100%" stopColor="#0C1C26" stopOpacity="0" />
          </radialGradient>
          <filter id="auth-dk-blur-soft" x="-25%" y="-25%" width="150%" height="150%">
            <feGaussianBlur stdDeviation="20" />
          </filter>
          <filter id="auth-dk-blur-fine" x="-20%" y="-20%" width="140%" height="140%">
            <feGaussianBlur stdDeviation="9" />
          </filter>
        </defs>
        <path
          d="M-36 310 C 62 246, 178 228, 286 154 C 350 110, 396 86, 456 64 L 456 196 C 362 232, 260 286, 146 316 C 68 336, 12 362, -36 392 Z"
          fill="url(#auth-dk-silk-1)"
          filter="url(#auth-dk-blur-soft)"
        />
        <path
          d="M-24 274 C 98 206, 224 214, 332 146 C 384 114, 414 96, 444 82"
          stroke="#9CEEFF"
          strokeOpacity="0.22"
          strokeWidth="12"
          strokeLinecap="round"
          fill="none"
          filter="url(#auth-dk-blur-fine)"
        />
        <path
          d="M-40 218 C 52 254, 158 296, 294 272 C 362 260, 404 238, 454 222 L 454 328 C 366 346, 222 362, 108 344 C 38 332, -8 310, -40 296 Z"
          fill="url(#auth-dk-silk-2)"
          filter="url(#auth-dk-blur-soft)"
        />
        <rect x="0" y="0" width="420" height="420" fill="url(#auth-dk-cta-bloom)" />
      </svg>

      <svg
        className={`auth-lg-waves auth-lg-waves--light ${!isDark ? 'is-active' : ''}`}
        viewBox="0 0 420 420"
        preserveAspectRatio="none"
      >
        <defs>
          <linearGradient id="auth-lt-silk-1" x1="0%" y1="36%" x2="100%" y2="70%">
            <stop offset="0%" stopColor="#94DEEC" stopOpacity="0.52" />
            <stop offset="46%" stopColor="#B8ECF5" stopOpacity="0.62" />
            <stop offset="82%" stopColor="#7FD6E8" stopOpacity="0.46" />
            <stop offset="100%" stopColor="#BCEBF4" stopOpacity="0.32" />
          </linearGradient>
          <linearGradient id="auth-lt-silk-2" x1="0%" y1="68%" x2="100%" y2="48%">
            <stop offset="0%" stopColor="#C8F1F8" stopOpacity="0.58" />
            <stop offset="52%" stopColor="#8EDCEE" stopOpacity="0.54" />
            <stop offset="100%" stopColor="#74D2E6" stopOpacity="0.48" />
          </linearGradient>
          <filter id="auth-lt-blur-soft" x="-20%" y="-20%" width="140%" height="140%">
            <feGaussianBlur stdDeviation="12" />
          </filter>
          <filter id="auth-lt-blur-fine" x="-15%" y="-15%" width="130%" height="130%">
            <feGaussianBlur stdDeviation="4" />
          </filter>
        </defs>
        <path
          d="M-36 140 C 66 154, 152 214, 266 226 C 338 234, 390 218, 456 184 L 456 304 C 368 332, 248 336, 134 294 C 52 264, 4 246, -36 250 Z"
          fill="url(#auth-lt-silk-1)"
          filter="url(#auth-lt-blur-soft)"
        />
        <path
          d="M-28 242 C 74 282, 210 296, 324 252 C 384 228, 418 206, 454 186 L 454 276 C 364 316, 224 344, 98 318 C 36 304, -2 290, -28 282 Z"
          fill="url(#auth-lt-silk-2)"
          filter="url(#auth-lt-blur-soft)"
        />
        <path
          d="M-24 152 C 80 170, 174 234, 294 238 C 358 240, 404 220, 444 196"
          stroke="#FFFFFF"
          strokeOpacity="0.72"
          strokeWidth="3.5"
          fill="none"
          filter="url(#auth-lt-blur-fine)"
        />
        <path
          d="M-24 244 C 82 288, 224 298, 344 254 C 390 236, 422 218, 448 200"
          stroke="#FFFFFF"
          strokeOpacity="0.65"
          strokeWidth="2.8"
          fill="none"
          filter="url(#auth-lt-blur-fine)"
        />
      </svg>
    </div>
  )
}

function AuthAlert({ title, message }: { title: string, message: string }) {
  return (
    <div className="auth-lg-alert" role="alert">
      <span aria-hidden="true">!</span>
      <div>
        <strong>{title}</strong>
        <p>{message}</p>
      </div>
    </div>
  )
}

function AuthEmailField({
  email,
  disabled = false,
  staggerIndex,
  onInteract,
  onChange,
}: {
  email: string
  disabled?: boolean
  staggerIndex?: number
  onInteract?: () => void
  onChange: (value: string) => void
}) {
  return (
    <label
      className={`auth-lg-field ${staggerIndex !== undefined ? 'auth-lg-stagger' : ''}`}
      style={staggerIndex !== undefined ? ({ '--stagger': staggerIndex } as CSSProperties) : undefined}
    >
      <span>Email</span>
      <div className="auth-lg-input-wrap">
        <Mail size={14.5} strokeWidth={1.55} className="auth-lg-field-icon" aria-hidden="true" />
        <input
          type="email"
          inputMode="email"
          autoComplete="username"
          value={email}
          placeholder="email@congty.com"
          disabled={disabled}
          onFocus={onInteract}
          onClick={onInteract}
          onChange={(event) => onChange(event.target.value)}
        />
      </div>
    </label>
  )
}

function AuthPasswordField({
  label = 'Mật khẩu',
  password,
  showPassword,
  autoComplete,
  disabled = false,
  staggerIndex,
  onInteract,
  onChange,
  onToggle,
}: {
  label?: string
  password: string
  showPassword: boolean
  autoComplete: string
  disabled?: boolean
  staggerIndex?: number
  onInteract?: () => void
  onChange: (value: string) => void
  onToggle: () => void
}) {
  return (
    <label
      className={`auth-lg-field ${staggerIndex !== undefined ? 'auth-lg-stagger' : ''}`}
      style={staggerIndex !== undefined ? ({ '--stagger': staggerIndex } as CSSProperties) : undefined}
    >
      <span>{label}</span>
      <div className="auth-lg-input-wrap">
        <LockKeyhole size={14.5} strokeWidth={1.55} className="auth-lg-field-icon" aria-hidden="true" />
        <input
          type={showPassword ? 'text' : 'password'}
          className={!showPassword ? 'is-masked' : ''}
          autoComplete={autoComplete}
          value={password}
          placeholder="••••••••"
          disabled={disabled}
          onFocus={onInteract}
          onClick={onInteract}
          onChange={(event) => onChange(event.target.value)}
        />
        <button
          type="button"
          className={`auth-lg-eye-btn ${showPassword ? 'is-visible' : ''}`}
          aria-label={showPassword ? 'Ẩn mật khẩu' : 'Hiện mật khẩu'}
          onClick={onToggle}
        >
          {showPassword ? <EyeOff size={14.5} strokeWidth={1.55} /> : <Eye size={14.5} strokeWidth={1.55} />}
        </button>
      </div>
    </label>
  )
}
