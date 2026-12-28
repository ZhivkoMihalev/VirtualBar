import type { ConversationSummary, Message } from '@/types'

let sequence = 0
const nextId = () => `00000000-0000-4000-9000-${String(++sequence).padStart(12, '0')}`

/** A conversation in the inbox, all of it read, unless the test says otherwise. */
export function conversation(overrides: Partial<ConversationSummary> = {}): ConversationSummary {
  return {
    otherUserId: nextId(),
    otherUserDisplayName: 'Collector',
    lastMessageContent: 'See you there.',
    lastMessageAt: '2026-12-01T12:00:00Z',
    lastMessageIsFromMe: true,
    unreadCount: 0,
    ...overrides,
  }
}

/** A message the signed-in collector received and has read, unless the test says otherwise. */
export function message(overrides: Partial<Message> = {}): Message {
  return {
    id: nextId(),
    senderId: nextId(),
    senderDisplayName: 'Collector',
    receiverId: nextId(),
    content: 'See you there.',
    isRead: true,
    createdAt: '2026-12-01T12:00:00Z',
    ...overrides,
  }
}
