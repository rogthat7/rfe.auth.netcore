/* ─── Axios Base Instance ─────────────────────────────────────────────────── */
import axios from 'axios'
import { useAuthStore } from '../store/auth.store'

const BASE_URL = (import.meta as { env: { VITE_AUTH_API_URL?: string } }).env.VITE_AUTH_API_URL || '/'

export const api = axios.create({
  baseURL: BASE_URL,
  headers: { 'Content-Type': 'application/json' },
  timeout: 10_000,
})

function isPublicLicensePortalRequest(url?: string, method?: string): boolean {
  if (!url) return false
  const normalizedMethod = (method ?? 'get').toLowerCase()
  const isPublicSubmit =
    normalizedMethod === 'post' &&
    url.includes('/api/licenses/requests') &&
    !url.includes('/approve') &&
    !url.includes('/reject')
  const isPublicStatus = url.includes('/api/licenses/requests/status')
  const isPublicAppsLookup =
    normalizedMethod === 'get' &&
    url.includes('/api/applications') &&
    typeof window !== 'undefined' &&
    window.location.pathname === '/request-license'

  return isPublicSubmit || isPublicStatus || isPublicAppsLookup
}

api.interceptors.request.use((config) => {
  const token = useAuthStore.getState().token
  if (token && !isPublicLicensePortalRequest(config.url, config.method)) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

api.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response?.status === 401) {
      const isLoginRequest = error.config?.url?.includes('/api/auth/login')
      const isPortalPage =
        typeof window !== 'undefined' && window.location.pathname === '/request-license'
      const isPublicRequest = isPublicLicensePortalRequest(
        error.config?.url,
        error.config?.method
      )

      if (!isLoginRequest && !isPortalPage && !isPublicRequest) {
        useAuthStore.getState().logout()
        window.location.href = '/login'
      }
    }
    return Promise.reject(error)
  }
)
