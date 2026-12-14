import axios from 'axios'

export const TOKEN_KEY = 'vbar_token'
export const USER_KEY = 'vbar_user'

/** The logout request, which carries the token of the session it ends (#246). */
export const LOGOUT_URL = '/auth/logout'

export const client = axios.create({
  baseURL: '/api',
})

client.interceptors.request.use((config) => {
  const token = localStorage.getItem(TOKEN_KEY)
  // A request that names its token keeps it: the logout sends the one it revokes, whatever is saved by then (#246).
  if (token && !config.headers.has('Authorization')) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

client.interceptors.response.use(
  (response) => response,
  (error) => {
    // A 401 ends the saved session and opens /login. Not one to the logout: the session it ended is gone already, and
    // the one saved by then may be a newer login's (#246).
    if (error.response?.status === 401 && error.config?.url !== LOGOUT_URL) {
      localStorage.removeItem(TOKEN_KEY)
      localStorage.removeItem(USER_KEY)
      window.location.href = '/login'
    }
    return Promise.reject(error)
  }
)
