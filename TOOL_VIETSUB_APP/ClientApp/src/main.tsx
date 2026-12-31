import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@fontsource-variable/inter'
import App from './App'
import { reportFrontendError } from './lib/frontendDiagnostics'
import './styles.css'
import './styles/capcut-redesign.css'
import './styles/auth-liquid-glass.css'

window.addEventListener('error', (event) => {
  reportFrontendError('window-error', event.error ?? event.message)
})

window.addEventListener('unhandledrejection', (event) => {
  reportFrontendError('unhandled-rejection', event.reason)
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
