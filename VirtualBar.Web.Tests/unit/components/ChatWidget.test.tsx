import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { login } from '@/api/authApi'
import { getConversation, getInbox, sendMessage } from '@/api/messagesApi'
import ChatWidget from '@/components/ChatWidget'
import { useAuth } from '@/contexts/useAuth'
import bg from '@/i18n/bg.json'
import type { Message } from '@/types'
import { conversation, message } from '../fixtures/messages'
import { deferred, fill, networkError, renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/authApi')
vi.mock('@/api/messagesApi')

const MARIA = conversation({ otherUserDisplayName: 'Maria' })
const PETAR = conversation({ otherUserDisplayName: 'Petar' })

const TEXT = 'Is it still for sale?'

const field = () => screen.getByPlaceholderText(bg.messages.inputPlaceholder)
const sendButton = () => screen.getByRole('button', { name: bg.messages.send })
const openChatWith = (name: string) => userEvent.click(screen.getByRole('button', { name: new RegExp(name) }))

/** Opens the inbox and the conversation with Maria. */
async function openMaria() {
  await userEvent.click(await screen.findByRole('button', { name: bg.messages.title }))
  await screen.findByRole('button', { name: /Maria/ })
  await openChatWith('Maria')
}

describe('ChatWidget — a message that was not sent (#257)', () => {
  beforeEach(() => {
    // jsdom has no layout: the scroll areas watch their size, and the thread scrolls to its last message.
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
    Element.prototype.scrollIntoView ??= () => {}
    signIn()
    vi.mocked(getInbox).mockResolvedValue([MARIA, PETAR])
    vi.mocked(getConversation).mockResolvedValue([])
  })

  /** The field was emptied before the server answered, and a failure showed nothing: the text was lost. */
  it('keeps the text in the field and says that it was not sent', async () => {
    vi.mocked(sendMessage).mockRejectedValue(networkError())
    renderWithProviders(<ChatWidget />)
    await openMaria()

    await fill(field(), TEXT)
    await userEvent.click(sendButton())

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.messages.notSent)
    expect(field()).toHaveValue(TEXT)
    expect(sendButton()).toBeEnabled()
  })

  it('sends the same text again, and then the error goes and the field is empty', async () => {
    vi.mocked(sendMessage).mockRejectedValueOnce(networkError()).mockResolvedValue(message())
    renderWithProviders(<ChatWidget />)
    await openMaria()
    await fill(field(), TEXT)
    await userEvent.click(sendButton())
    await screen.findByRole('alert')

    await userEvent.click(sendButton())

    await waitFor(() => expect(field()).toHaveValue(''))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(vi.mocked(sendMessage).mock.calls).toEqual([
      [MARIA.otherUserId, TEXT],
      [MARIA.otherUserId, TEXT],
    ])
  })

  it('keeps the text until the server accepts it, and then only what was typed meanwhile', async () => {
    const answer = deferred<Message>()
    vi.mocked(sendMessage).mockReturnValue(answer.promise)
    renderWithProviders(<ChatWidget />)
    await openMaria()
    await fill(field(), TEXT)
    await userEvent.click(sendButton())

    expect(await screen.findByRole('button', { name: bg.messages.sending })).toBeDisabled()
    expect(field()).toHaveValue(TEXT)
    await fill(field(), ' I can come today.')
    answer.resolve(message())

    await waitFor(() => expect(field()).toHaveValue('I can come today.'))
  })

  /** The text is still in the field after the first Enter, so only the check in the cache stops the second one. */
  it('sends a message once when Enter is pressed twice before the page is drawn again', async () => {
    vi.mocked(sendMessage).mockReturnValue(deferred<Message>().promise)
    renderWithProviders(<ChatWidget />)
    await openMaria()
    await fill(field(), TEXT)

    // Inside one act() React draws the page again only after both.
    act(() => {
      fireEvent.keyDown(field(), { key: 'Enter' })
      fireEvent.keyDown(field(), { key: 'Enter' })
    })

    await screen.findByRole('button', { name: bg.messages.sending })
    expect(sendMessage).toHaveBeenCalledTimes(1)
  })

  /** The field kept its text when another conversation opened, so a message could go to the wrong collector. */
  it('keeps an unfinished text in its own conversation', async () => {
    renderWithProviders(<ChatWidget />)
    await openMaria()
    await fill(field(), TEXT)

    await openChatWith('Petar')
    expect(field()).toHaveValue('')

    await openChatWith('Maria')
    expect(field()).toHaveValue(TEXT)
  })

  it('shows a failure in the conversation it belongs to, when another one is open by then', async () => {
    const answer = deferred<Message>()
    vi.mocked(sendMessage).mockReturnValue(answer.promise)
    renderWithProviders(<ChatWidget />)
    await openMaria()
    await fill(field(), TEXT)
    await userEvent.click(sendButton())

    // Still on its way: it cannot be sent a second time by coming back to the conversation.
    await openChatWith('Petar')
    expect(sendButton()).toBeInTheDocument()
    await openChatWith('Maria')
    expect(await screen.findByRole('button', { name: bg.messages.sending })).toBeDisabled()

    await openChatWith('Petar')
    answer.reject(networkError())
    await openChatWith('Maria')

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.messages.notSent)
    expect(field()).toHaveValue(TEXT)
    await openChatWith('Petar')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(field()).toHaveValue('')
  })

  it('leaves no text for another collector who logs in on the same tab', async () => {
    vi.mocked(login).mockResolvedValue({ token: 'next', user: { ...signedInUser, id: 'next-collector' } })
    renderWithProviders(
      <>
        <LogInAsAnother />
        <ChatWidget />
      </>,
    )
    await openMaria()
    await fill(field(), TEXT)

    await userEvent.click(screen.getByRole('button', { name: 'log in' }))

    await waitFor(() => expect(field()).toHaveValue(''))
  })
})

/** The login page's part: `/login` opens for a collector who is already logged in too. */
function LogInAsAnother() {
  const { login } = useAuth()
  return <button onClick={() => void login('next@example.com', 'password')}>log in</button>
}
