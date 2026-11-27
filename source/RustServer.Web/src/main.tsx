import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import App from './app/App'
import './app/styles/globals.css'

function renderApp() {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <App />
    </StrictMode>,
  )
}

if (import.meta.env.MODE === 'demo') {
  import('./mocks/browser').then(({ startMocks }) => startMocks()).then(renderApp).catch(() => {
    document.getElementById('root')!.textContent = 'Demo could not start its service worker.'
  })
} else {
  renderApp()
}
