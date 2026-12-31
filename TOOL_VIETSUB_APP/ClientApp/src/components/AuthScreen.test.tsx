import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { AuthScreen } from './AuthScreen'
import type { AuthState, RegistrationState } from '../types'

const signedOutAuth: AuthState = {
  status: 'unauthenticated',
  account: null,
  entitlements: null,
  history: null,
  errorCode: null,
  errorMessage: null,
}

const emptyRegistration: RegistrationState = {
  busy: false,
  operation: null,
  challenge: null,
  errorCode: null,
  errorMessage: null,
}

function renderAuth(options?: {
  initialMode?: 'login' | 'register'
  authState?: AuthState
  registrationState?: RegistrationState
  theme?: 'dark' | 'light'
  maximized?: boolean
}) {
  return renderToStaticMarkup(
    <AuthScreen
      authState={options?.authState ?? signedOutAuth}
      registrationState={options?.registrationState ?? emptyRegistration}
      initialMode={options?.initialMode ?? 'login'}
      maximized={options?.maximized ?? false}
      theme={options?.theme ?? 'light'}
      onToggleTheme={vi.fn()}
      onLogin={vi.fn()}
      onRegister={vi.fn()}
      onVerifyOtp={vi.fn()}
      onResendOtp={vi.fn()}
      onResetRegistration={vi.fn()}
      onRetry={vi.fn()}
    />,
  )
}

describe('AuthScreen Liquid Glass compact redesign', () => {
  it('renders compact Login view with top-left brand, top-right controls, no tabs, no AI text, and no redundant heading', () => {
    const html = renderAuth({ initialMode: 'login', theme: 'light' })

    expect(html).toContain('TOOL VIETSUB')
    expect(html).toContain('brand-mark-orb--light is-active')
    expect(html).toContain('auth-lg-waves--light is-active')
    expect(html).toContain('ui-theme-morph is-light')
    expect(html).toContain('ui-win-icon--maximize is-normal')
    expect(html).toContain('auth-lg-view auth-lg-view--initial')
    expect(html).toContain('Chuyển sang chế độ tối')
    expect(html).toContain('Thu nhỏ cửa sổ')
    expect(html).toContain('Phóng to cửa sổ')
    expect(html).toContain('Đóng ứng dụng')
    expect(html).toContain('Email')
    expect(html).toContain('email@congty.com')
    expect(html).toContain('Mật khẩu')
    expect(html).toContain('Đăng nhập')
    expect(html).toContain('Chưa có tài khoản?')
    expect(html).toContain('Đăng ký')

    // Strictly removed elements
    expect(html).not.toContain('role="tablist"')
    expect(html).not.toContain('Vietnamese AI Studio')
    expect(html).not.toContain('Studio phụ đề')
    expect(html).not.toContain('<h1')
    expect(html).not.toContain('<h2')
    expect(html).not.toContain('Phiên đăng nhập được mã hóa')
  })

  it('renders standalone compact Register view with 4 fields and footer link back to Login', () => {
    const html = renderAuth({ initialMode: 'register', theme: 'dark', maximized: true })

    expect(html).toContain('TOOL VIETSUB')
    expect(html).toContain('brand-mark-orb--dark is-active')
    expect(html).toContain('auth-lg-waves--dark is-active')
    expect(html).toContain('ui-theme-morph is-dark')
    expect(html).toContain('ui-win-icon--maximize is-maximized')
    expect(html).toContain('Khôi phục cửa sổ')
    expect(html).toContain('Chuyển sang chế độ sáng')
    expect(html).toContain('Họ và tên')
    expect(html).toContain('Nguyễn Văn A')
    expect(html).toContain('Email')
    expect(html).toContain('Mật khẩu')
    expect(html).toContain('Xác nhận')
    expect(html).toContain('Đã có tài khoản?')
    expect(html).toContain('Đăng nhập')

    expect(html).not.toContain('role="tablist"')
    expect(html).not.toContain('<h1')
    expect(html).not.toContain('<h2')
    expect(html).not.toContain('OTP hết hạn sau 5 phút')
  })

  it('renders compact OTP verification view when registration challenge is active', () => {
    const html = renderAuth({
      initialMode: 'register',
      registrationState: {
        ...emptyRegistration,
        challenge: {
          challengeId: 'ch-1',
          maskedEmail: 'n***@congty.com',
          expiresAtUtc: new Date(Date.now() + 300_000).toISOString(),
          resendAtUtc: new Date(Date.now() + 45_000).toISOString(),
          resendsRemaining: 2,
        },
      },
    })

    expect(html).toContain('n***@congty.com')
    expect(html).toContain('Chữ số OTP 1')
    expect(html).toContain('Chữ số OTP 6')
    expect(html).toContain('Xác nhận')
    expect(html).toContain('Đổi email')
  })
})
