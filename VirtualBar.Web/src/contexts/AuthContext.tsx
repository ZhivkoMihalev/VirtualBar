import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { AuthContextValue, EmailLanguage, RegisterOutcome, User } from '../types'
import * as authApi from '../api/authApi'
import { TOKEN_KEY, USER_KEY } from '../api/client'
import { AuthContext } from './useAuth'

// localStorage is synchronous, so the saved session is read while the state is created: the first render
// already knows who is logged in, instead of rendering logged-out and correcting itself in an effect.
function readStoredSession(): { token: string; user: User } | null {
  const storedToken = localStorage.getItem(TOKEN_KEY)
  const storedUser = localStorage.getItem(USER_KEY)

  if (!storedToken || !storedUser) return null

  try {
    return { token: storedToken, user: JSON.parse(storedUser) }
  } catch {
    localStorage.removeItem(TOKEN_KEY)
    localStorage.removeItem(USER_KEY)
    return null
  }
}

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const queryClient = useQueryClient()
  const [storedSession] = useState(readStoredSession)
  const [user, setUser] = useState<User | null>(storedSession?.user ?? null)
  const [token, setToken] = useState<string | null>(storedSession?.token ?? null)

  // Whatever was read before belongs to a visitor: a bar without its prices, a feed without the collectors one follows. No
  // query key says who asked, so without this it would be shown to the collector for up to 30 s (#282). Only the queries
  // go, not the whole cache as on logout: the login form's own request is still running.
  const startSession = (newToken: string, newUser: User) => {
    localStorage.setItem(TOKEN_KEY, newToken)
    localStorage.setItem(USER_KEY, JSON.stringify(newUser))
    queryClient.removeQueries()
    setToken(newToken)
    setUser(newUser)
  }

  // login and register deliberately set no app-wide loading state: the routes would swap to a spinner,
  // unmount the form, and lose the error a failed attempt sets on it. The forms show their own pending state.
  const login = async (email: string, password: string) => {
    const { token: newToken, user: newUser } = await authApi.login(email, password)
    startSession(newToken, newUser)
  }

  // With email confirmation on, the API creates the account but issues no token: nothing is stored, and the
  // register page asks the user to open the link in their email.
  const register = async (
    email: string,
    password: string,
    displayName: string,
    language: EmailLanguage,
  ): Promise<RegisterOutcome> => {
    const response = await authApi.register(email, password, displayName, language)
    if (response.requiresEmailConfirmation) return 'emailConfirmationRequired'

    startSession(response.token, response.user)
    return 'signedIn'
  }

  // Ends the session here at once, then on the server with the session's own token, which the server revokes (#246);
  // the request used to read the token from storage after it was removed, so it revoked nothing. Every cached list
  // goes with the session: no query key names its collector, so the next one to log in on this tab would see them.
  const logout = () => {
    const ending = token
    localStorage.removeItem(TOKEN_KEY)
    localStorage.removeItem(USER_KEY)
    setToken(null)
    setUser(null)
    queryClient.clear()
    if (ending) {
      authApi.logout(ending).catch(() => {
        // The session has ended here whatever the server answers; a token it did not revoke expires on its own.
      })
    }
  }

  const updateUser = (patch: Partial<User>) => {
    setUser(prev => {
      if (!prev) return prev
      const updated = { ...prev, ...patch }
      localStorage.setItem(USER_KEY, JSON.stringify(updated))
      return updated
    })
  }

  const value: AuthContextValue = {
    user,
    token,
    isAuthenticated: !!token && !!user,
    login,
    register,
    logout,
    updateUser,
  }

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
