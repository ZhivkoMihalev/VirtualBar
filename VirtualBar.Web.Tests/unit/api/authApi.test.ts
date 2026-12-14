import { AxiosError, type AxiosAdapter, type InternalAxiosRequestConfig } from 'axios'
import { afterEach, describe, expect, it } from 'vitest'
import { logout } from '@/api/authApi'
import { client, TOKEN_KEY, USER_KEY } from '@/api/client'

/**
 * These tests are about the API layer itself, so they keep the real `client` and its interceptors and replace only
 * the network under it: each test answers the request with a status and keeps what was sent.
 */
const network = client.defaults.adapter
const sent: InternalAxiosRequestConfig[] = []

function answer(status: number) {
  const adapter: AxiosAdapter = async config => {
    sent.push(config)
    const response = { data: {}, status, statusText: '', headers: {}, config }
    if (status >= 400) {
      throw new AxiosError(`Request failed with status code ${status}`, AxiosError.ERR_BAD_REQUEST, config, null, response)
    }
    return response
  }
  client.defaults.adapter = adapter
}

afterEach(() => {
  client.defaults.adapter = network
  sent.length = 0
})

/**
 * The logout request carries the token of the session it ends. The caller has already removed that token from
 * storage, and the request used to read it there, so it went without one and revoked nothing (#246).
 */
describe('authApi.logout', () => {
  it('sends the token it is given, whatever session is saved by then', async () => {
    localStorage.setItem(TOKEN_KEY, 'a-newer-token')
    answer(200)

    await logout('the-ending-token')

    expect(sent).toHaveLength(1)
    expect(sent[0].method).toBe('post')
    expect(sent[0].url).toBe('/auth/logout')
    expect(sent[0].headers.Authorization).toBe('Bearer the-ending-token')
  })

  it('leaves the saved session alone when the API refuses a token that no longer works', async () => {
    localStorage.setItem(TOKEN_KEY, 'a-newer-token')
    localStorage.setItem(USER_KEY, '{"id":"1"}')
    answer(401)

    await expect(logout('a-revoked-token')).rejects.toBeInstanceOf(AxiosError)

    expect(localStorage.getItem(TOKEN_KEY)).toBe('a-newer-token')
    expect(localStorage.getItem(USER_KEY)).toBe('{"id":"1"}')
  })
})
