import { client, LOGOUT_URL } from './client'
import type { AuthResponse, EmailLanguage, RegisterResponse } from '../types'

export async function login(email: string, password: string): Promise<AuthResponse> {
  const response = await client.post<AuthResponse>('/auth/login', { email, password })
  return response.data
}

export async function register(
  email: string,
  password: string,
  displayName: string,
  language: EmailLanguage,
): Promise<RegisterResponse> {
  const response = await client.post<RegisterResponse>('/auth/register', {
    email,
    password,
    displayName,
    language,
  })
  return response.data
}

/**
 * Ends a session on the server, which rotates the user's security stamp, so every token issued until now stops working.
 * It carries the token of the session it ends: the caller has removed that token from storage by then (#246).
 */
export async function logout(token: string): Promise<void> {
  await client.post(LOGOUT_URL, null, { headers: { Authorization: `Bearer ${token}` } })
}

export async function forgotPassword(email: string, language: EmailLanguage): Promise<void> {
  await client.post('/auth/forgot-password', { email, language })
}

export async function resetPassword(
  email: string,
  token: string,
  newPassword: string,
): Promise<void> {
  await client.post('/auth/reset-password', { email, token, newPassword })
}

export async function confirmEmail(email: string, token: string): Promise<void> {
  await client.post('/auth/confirm-email', { email, token })
}

/** The API answers the same whether or not the account exists, so success does not mean an email was sent. */
export async function resendConfirmation(email: string, language: EmailLanguage): Promise<void> {
  await client.post('/auth/resend-confirmation', { email, language })
}
