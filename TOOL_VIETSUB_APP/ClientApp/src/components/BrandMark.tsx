import type { ThemeMode } from '../lib/theme'

type BrandMarkProps = {
  size?: number
  variant?: 'default' | 'glass-orb'
  theme?: ThemeMode
}

export function BrandMark({ size = 22, variant = 'default', theme = 'dark' }: BrandMarkProps) {
  if (variant === 'glass-orb') {
    const isDark = theme === 'dark'

    return (
      <span
        className={`brand-mark-orb-stage ${isDark ? 'is-dark' : 'is-light'}`}
        style={{ width: size, height: size }}
        aria-hidden="true"
      >
        <svg
          className={`brand-mark-orb brand-mark-orb--dark ${isDark ? 'is-active' : ''}`}
          width={size}
          height={size}
          viewBox="0 0 40 40"
          fill="none"
        >
          <defs>
            <radialGradient id="tvs-orb-dark-fill" cx="34%" cy="26%" r="76%">
              <stop offset="0%" stopColor="#65B8CC" stopOpacity="0.28" />
              <stop offset="48%" stopColor="#163242" stopOpacity="0.72" />
              <stop offset="86%" stopColor="#0D2230" stopOpacity="0.88" />
              <stop offset="100%" stopColor="#48CBE0" stopOpacity="0.34" />
            </radialGradient>
            <linearGradient id="tvs-orb-dark-rim" x1="6" y1="5" x2="34" y2="35" gradientUnits="userSpaceOnUse">
              <stop offset="0%" stopColor="#E6FAFF" stopOpacity="0.82" />
              <stop offset="45%" stopColor="#7ADAF0" stopOpacity="0.42" />
              <stop offset="100%" stopColor="#9AF1FF" stopOpacity="0.78" />
            </linearGradient>
            <linearGradient id="tvs-orb-dark-wave" x1="21" y1="18" x2="29" y2="30" gradientUnits="userSpaceOnUse">
              <stop offset="0%" stopColor="#8BF6FF" />
              <stop offset="100%" stopColor="#2CD0E6" />
            </linearGradient>
          </defs>
          <circle cx="20" cy="20" r="18.2" fill="url(#tvs-orb-dark-fill)" stroke="url(#tvs-orb-dark-rim)" strokeWidth="1.35" />
          <path
            d="M10.8 9.2C14.2 6.0 20.5 5.1 25.8 7.0"
            stroke="#FFFFFF"
            strokeOpacity="0.58"
            strokeWidth="1.35"
            strokeLinecap="round"
          />
          <path
            d="M17.2 26.2H13.4C11.96 26.2 10.8 25.04 10.8 23.6V15.8C10.8 14.36 11.96 13.2 13.4 13.2H24.6C26.04 13.2 27.2 14.36 27.2 15.8V17.6"
            stroke="#ECF9FF"
            strokeWidth="1.6"
            strokeLinecap="round"
            strokeLinejoin="round"
          />
          <path
            d="M16.5 16.55C16.5 15.93 17.18 15.56 17.71 15.88L22.15 18.63C22.64 18.94 22.64 19.66 22.15 19.97L17.71 22.72C17.18 23.04 16.5 22.67 16.5 22.05V16.55Z"
            fill="#F2FCFF"
          />
          <rect x="20.4" y="21.5" width="1.7" height="5.2" rx="0.85" fill="url(#tvs-orb-dark-wave)" />
          <rect x="23.0" y="19.4" width="1.7" height="9.1" rx="0.85" fill="url(#tvs-orb-dark-wave)" />
          <rect x="25.6" y="20.8" width="1.7" height="6.8" rx="0.85" fill="url(#tvs-orb-dark-wave)" />
          <rect x="28.2" y="22.4" width="1.7" height="3.8" rx="0.85" fill="url(#tvs-orb-dark-wave)" />
        </svg>

        <svg
          className={`brand-mark-orb brand-mark-orb--light ${!isDark ? 'is-active' : ''}`}
          width={size}
          height={size}
          viewBox="0 0 40 40"
          fill="none"
        >
          <defs>
            <radialGradient id="tvs-orb-light-fill" cx="30%" cy="24%" r="76%">
              <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.98" />
              <stop offset="56%" stopColor="#EBF8FC" stopOpacity="0.84" />
              <stop offset="86%" stopColor="#CBEFF7" stopOpacity="0.72" />
              <stop offset="100%" stopColor="#A6E3F0" stopOpacity="0.82" />
            </radialGradient>
            <linearGradient id="tvs-orb-light-rim" x1="5" y1="4" x2="35" y2="36" gradientUnits="userSpaceOnUse">
              <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.98" />
              <stop offset="52%" stopColor="#9EDCEB" stopOpacity="0.72" />
              <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0.92" />
            </linearGradient>
            <linearGradient id="tvs-orb-light-play" x1="12" y1="11" x2="26" y2="27" gradientUnits="userSpaceOnUse">
              <stop offset="0%" stopColor="#4CE4F3" />
              <stop offset="55%" stopColor="#14B8CE" />
              <stop offset="100%" stopColor="#0794AA" />
            </linearGradient>
          </defs>
          <circle cx="20" cy="20" r="18.2" fill="url(#tvs-orb-light-fill)" stroke="url(#tvs-orb-light-rim)" strokeWidth="1.45" />
          <path
            d="M11.2 11.4C14.5 8.1 20.3 7.3 25.1 9.3"
            stroke="#FFFFFF"
            strokeOpacity="0.95"
            strokeWidth="1.8"
            strokeLinecap="round"
          />
          <path
            d="M13.6 12.6C13.6 11.45 14.86 10.76 15.83 11.37L25.42 17.34C26.34 17.91 26.34 19.25 25.42 19.82L15.83 25.79C14.86 26.4 13.6 25.71 13.6 24.56V12.6Z"
            fill="url(#tvs-orb-light-play)"
          />
          <rect x="19.3" y="21.0" width="9.8" height="7.6" rx="3.4" fill="#EFF9FC" fillOpacity="0.88" />
          <rect x="20.1" y="22.4" width="1.65" height="4.4" rx="0.82" fill="#24C2D6" />
          <rect x="22.6" y="20.2" width="1.65" height="8.4" rx="0.82" fill="#0CA7BD" />
          <rect x="25.1" y="21.5" width="1.65" height="6.0" rx="0.82" fill="#1AB6CC" />
          <rect x="27.6" y="22.9" width="1.65" height="3.5" rx="0.82" fill="#4FDCEB" />
        </svg>
      </span>
    )
  }

  return (
    <svg
      className="brand-mark-svg"
      width={size}
      height={size}
      viewBox="0 0 28 28"
      fill="none"
      aria-hidden="true"
    >
      <defs>
        <linearGradient id="tool-vietsub-mark-grad" x1="2" y1="2" x2="26" y2="26" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#19DDE6" />
          <stop offset="100%" stopColor="#009CA8" />
        </linearGradient>
      </defs>
      <rect width="28" height="28" rx="7" fill="url(#tool-vietsub-mark-grad)" />
      <rect x="6.5" y="10.5" width="2.2" height="7" rx="1.1" fill="#FFFFFF" opacity="0.88" />
      <rect x="10.4" y="7.5" width="2.2" height="13" rx="1.1" fill="#FFFFFF" />
      <path d="M15.2 8.7C15.2 7.82 16.18 7.3 16.92 7.79L21.95 11.09C22.61 11.52 22.61 12.48 21.95 12.91L16.92 16.21C16.18 16.7 15.2 16.18 15.2 15.3V8.7Z" fill="#FFFFFF" />
      <rect x="15.2" y="18.6" width="6.8" height="2" rx="1" fill="#FFFFFF" opacity="0.9" />
    </svg>
  )
}
