import type { ThemeMode } from '../lib/theme'

type ThemeMorphIconProps = {
  theme: ThemeMode
  size?: number
}

export function ThemeMorphIcon({ theme, size = 14 }: ThemeMorphIconProps) {
  const isDark = theme === 'dark'

  return (
    <span
      className={`ui-theme-morph ${isDark ? 'is-dark' : 'is-light'}`}
      style={{ width: size, height: size }}
      aria-hidden="true"
    >
      <svg
        className="ui-theme-morph__glyph ui-theme-morph__sun"
        width={size}
        height={size}
        viewBox="0 0 18 18"
        fill="none"
      >
        <circle cx="9" cy="9" r="3.1" stroke="currentColor" strokeWidth="1.45" />
        <path
          d="M9 2.3v1.6M9 14.1v1.6M2.3 9h1.6M14.1 9h1.6M4.26 4.26l1.13 1.13M12.61 12.61l1.13 1.13M13.74 4.26l-1.13 1.13M5.39 12.61l-1.13 1.13"
          stroke="currentColor"
          strokeWidth="1.4"
          strokeLinecap="round"
        />
      </svg>

      <svg
        className="ui-theme-morph__glyph ui-theme-morph__moon"
        width={size}
        height={size}
        viewBox="0 0 18 18"
        fill="none"
      >
        <path
          d="M14.7 10.65A6.15 6.15 0 0 1 7.35 3.3a6.2 6.2 0 1 0 7.35 7.35Z"
          stroke="currentColor"
          strokeWidth="1.5"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      </svg>
    </span>
  )
}

type WindowIconProps = {
  size?: number
}

export function MinimizeControlIcon({ size = 11.5 }: WindowIconProps) {
  return (
    <svg
      className="ui-win-icon ui-win-icon--minimize"
      width={size}
      height={size}
      viewBox="0 0 14 14"
      fill="none"
      aria-hidden="true"
    >
      <path
        className="ui-win-icon__bar"
        d="M2.6 7h8.8"
        stroke="currentColor"
        strokeWidth="1.45"
        strokeLinecap="round"
      />
    </svg>
  )
}

export function MaximizeRestoreControlIcon({
  maximized,
  size = 11.5,
}: WindowIconProps & { maximized: boolean }) {
  return (
    <svg
      className={`ui-win-icon ui-win-icon--maximize ${maximized ? 'is-maximized' : 'is-normal'}`}
      width={size}
      height={size}
      viewBox="0 0 14 14"
      fill="none"
      aria-hidden="true"
    >
      <path
        className="ui-win-icon__back-frame"
        d="M4.6 4.55V3.45A1.25 1.25 0 0 1 5.85 2.2h4.7A1.25 1.25 0 0 1 11.8 3.45v4.7a1.25 1.25 0 0 1-1.25 1.25H9.45"
        stroke="currentColor"
        strokeWidth="1.4"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
      <rect
        className="ui-win-icon__front-frame"
        x="2.6"
        y="2.6"
        width="8.8"
        height="8.8"
        rx="1.65"
        stroke="currentColor"
        strokeWidth="1.45"
      />
    </svg>
  )
}

export function CloseControlIcon({ size = 11.5 }: WindowIconProps) {
  return (
    <svg
      className="ui-win-icon ui-win-icon--close"
      width={size}
      height={size}
      viewBox="0 0 14 14"
      fill="none"
      aria-hidden="true"
    >
      <path
        d="M3.3 3.3 10.7 10.7M10.7 3.3 3.3 10.7"
        stroke="currentColor"
        strokeWidth="1.5"
        strokeLinecap="round"
      />
    </svg>
  )
}
