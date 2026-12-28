import { useEffect, useMemo, useRef, useState } from 'react'
import { useIsMutating, useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { ArrowLeft, MessageCircle, X } from 'lucide-react'
import { useAuth } from '../contexts/useAuth'
import { useChat } from '../contexts/useChat'
import { getInbox, getConversation, sendMessage, markRead } from '../api/messagesApi'
import { getUserProfile } from '../api/usersApi'
import type { ChatDraft, ConversationSummary, Message } from '../types'
import { formatDate, formatTime } from '@/lib/localeFormat'
import { cn } from '@/lib/utils'
import Avatar from './Avatar'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Textarea } from '@/components/ui/textarea'
import { ScrollArea } from '@/components/ui/scroll-area'

/** "15 дек" / "15 Dec": the day of a message sent before today. */
const DAY_AND_MONTH: Intl.DateTimeFormatOptions = { day: '2-digit', month: 'short' }

const EMPTY_DRAFT: ChatDraft = { text: '', notSent: false }

/** A panel takes a phone's width and never more than the screen's height, so its header stays in reach (#262). */
const PANEL =
  'pointer-events-auto flex h-[480px] max-h-dvh w-full flex-col overflow-hidden rounded-t-lg border border-b-0 border-border bg-popover shadow-2xl'

/** What stays in the field once `sent` went out: nothing, or what was typed after it while it was on its way (#257). */
function withoutSent(text: string, sent: string): string {
  const typed = text.trimStart()
  return typed.startsWith(sent) ? typed.slice(sent.length).trimStart() : text
}

/** When a message was sent, in the interface's language (#152): the time for today's, the day for older ones. */
function formatSentAt(iso: string, language: string): string {
  const date = new Date(iso)
  const now = new Date()
  const sameDay =
    date.getFullYear() === now.getFullYear() &&
    date.getMonth() === now.getMonth() &&
    date.getDate() === now.getDate()

  return sameDay ? formatTime(date, language) : formatDate(date, language, DAY_AND_MONTH)
}

function ConversationCard({
  conversation,
  selected,
  you,
  onSelect,
}: {
  conversation: ConversationSummary
  selected: boolean
  you: string
  onSelect: (userId: string) => void
}) {
  const { i18n } = useTranslation()
  const preview =
    conversation.lastMessageContent.length > 40
      ? `${conversation.lastMessageContent.slice(0, 40)}…`
      : conversation.lastMessageContent

  return (
    <button
      onClick={() => onSelect(conversation.otherUserId)}
      className={cn(
        'flex w-full cursor-pointer items-center gap-3 border-b border-l-[3px] border-border/50 px-3.5 py-3 text-left transition-colors',
        selected ? 'border-l-primary bg-accent' : 'border-l-transparent hover:bg-accent/50',
      )}
    >
      <Avatar
        displayName={conversation.otherUserDisplayName}
        avatarUrl={conversation.otherUserAvatarUrl}
        size={40}
      />
      <div className="min-w-0 flex-1">
        <div className="flex items-baseline justify-between gap-2">
          <span className="truncate text-sm font-medium text-foreground">
            {conversation.otherUserDisplayName}
          </span>
          <span className="shrink-0 text-[10px] text-muted-foreground">
            {formatSentAt(conversation.lastMessageAt, i18n.language)}
          </span>
        </div>
        <div className="mt-0.5 flex items-center justify-between gap-2">
          <span className="truncate text-xs text-muted-foreground">
            {conversation.lastMessageIsFromMe ? `${you}: ${preview}` : preview}
          </span>
          {conversation.unreadCount > 0 && (
            <Badge className="min-w-5 shrink-0 justify-center rounded-full px-1.5">
              {conversation.unreadCount}
            </Badge>
          )}
        </div>
      </div>
    </button>
  )
}

function MessageBubble({ message, mine }: { message: Message; mine: boolean }) {
  const { i18n } = useTranslation()

  return (
    <div className={cn('flex', mine ? 'justify-end' : 'justify-start')}>
      <div
        className={cn(
          'max-w-[75%] rounded-lg border px-3 py-2',
          mine ? 'border-primary/30 bg-primary/15' : 'border-border bg-muted',
        )}
      >
        <div className="whitespace-pre-wrap break-words text-sm leading-snug text-foreground">
          {message.content}
        </div>
        <div className="mt-1 text-right text-[10px] text-muted-foreground">
          {formatSentAt(message.createdAt, i18n.language)}
        </div>
      </div>
    </div>
  )
}

function InboxPanel({
  onSelect,
  onClose,
  selectedUserId,
}: {
  onSelect: (userId: string) => void
  onClose: () => void
  selectedUserId: string | null
}) {
  const { t } = useTranslation()

  const { data: inbox = [], isLoading, isError } = useQuery({
    queryKey: ['inbox'],
    queryFn: getInbox,
    staleTime: 30_000,
    refetchInterval: 30_000,
  })

  return (
    <div className={cn(PANEL, 'md:w-[300px]', selectedUserId && 'max-md:hidden')}>
      <div className="flex shrink-0 items-center justify-between border-b border-border px-4 py-3.5">
        <span className="text-sm font-medium tracking-wide text-primary">{t('messages.title')}</span>
        <Button
          variant="ghost"
          size="icon-xs"
          onClick={onClose}
          aria-label={t('messages.close')}
          className="max-md:-my-1.5 max-md:-mr-2 max-md:size-8"
        >
          <X className="size-4 max-md:size-5" />
        </Button>
      </div>

      <ScrollArea className="min-h-0 flex-1">
        <div className="w-full">
          {isLoading && (
            <div className="px-4 py-10 text-center text-xs tracking-wide text-primary">
              {t('messages.loading')}
            </div>
          )}

          {isError && !isLoading && (
            <div className="px-4 py-10 text-center text-sm italic text-destructive">
              {t('messages.error')}
            </div>
          )}

          {!isLoading && !isError && inbox.length === 0 && (
            <div className="px-4 py-10 text-center text-sm italic text-muted-foreground">
              {t('messages.noConversations')}
            </div>
          )}

          {!isLoading && !isError &&
            inbox.map(conversation => (
              <ConversationCard
                key={conversation.otherUserId}
                conversation={conversation}
                selected={conversation.otherUserId === selectedUserId}
                you={t('messages.you')}
                onSelect={onSelect}
              />
            ))}
        </div>
      </ScrollArea>
    </div>
  )
}

/**
 * One conversation. Its draft lives in the widget, not here: the window goes away when another conversation opens, and
 * neither the text nor a failure to send it may be lost with it or show up in the other one (#257).
 *
 * On a phone it covers the inbox and the round button, so there it has a way back to the inbox, and its X closes the
 * whole chat (#262).
 */
function ChatWindow({
  userId,
  draft,
  onDraftChange,
  onClose,
  onCloseChat,
}: {
  userId: string
  draft: ChatDraft
  onDraftChange: (change: (draft: ChatDraft) => ChatDraft) => void
  onClose: () => void
  onCloseChat: () => void
}) {
  const { t } = useTranslation()
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const endRef = useRef<HTMLDivElement>(null)

  const inbox = queryClient.getQueryData<ConversationSummary[]>(['inbox'])

  const {
    data: thread = [],
    isLoading,
    isError,
  } = useQuery({
    queryKey: ['conversation', userId],
    queryFn: () => getConversation(userId),
    enabled: !!userId,
  })

  const knownName =
    inbox?.find(c => c.otherUserId === userId)?.otherUserDisplayName ??
    thread.find(m => m.senderId === userId)?.senderDisplayName

  // A new conversation is in neither, so its name comes from the profile, under the key the public bar uses (#263).
  const { data: profile } = useQuery({
    queryKey: ['profile', userId],
    queryFn: () => getUserProfile(userId),
    enabled: !knownName,
  })
  const headerName = knownName ?? profile?.displayName ?? ''

  const markReadMutation = useMutation({
    mutationFn: markRead,
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['inbox'] })
    },
  })

  // The text stays in the field until the server accepts it, so a failure loses nothing (#257).
  const sendKey = ['sendMessage', userId]
  const sendMutation = useMutation({
    mutationKey: sendKey,
    mutationFn: (content: string) => sendMessage(userId, content),
    onMutate: () => onDraftChange(current => ({ ...current, notSent: false })),
    onError: () => onDraftChange(current => ({ ...current, notSent: true })),
    onSuccess: (_message, content) => {
      onDraftChange(current => ({ ...current, text: withoutSent(current.text, content) }))
      queryClient.invalidateQueries({ queryKey: ['inbox'] })
      queryClient.invalidateQueries({ queryKey: ['conversation', userId] })
    },
  })

  // Read from the cache, not from the mutation above: a message may still be on its way from before the window closed.
  const isSending = useIsMutating({ mutationKey: sendKey }) > 0

  const currentUserId = user?.id ?? ''

  const unreadIds = useMemo(
    () =>
      thread
        .filter(m => !m.isRead && m.senderId !== currentUserId)
        .map(m => m.id),
    [thread, currentUserId],
  )

  const markReadMutate = markReadMutation.mutate
  useEffect(() => {
    for (const id of unreadIds) {
      markReadMutate(id)
    }
  }, [unreadIds, markReadMutate])

  useEffect(() => {
    endRef.current?.scrollIntoView({ block: 'end' })
  }, [thread])

  const handleSend = () => {
    const content = draft.text.trim()
    // Asked at this moment, not taken from the last render: a second Enter can come before the page is drawn again.
    if (!content || queryClient.isMutating({ mutationKey: sendKey }) > 0) {
      return
    }
    sendMutation.mutate(content)
  }

  return (
    <div className={cn(PANEL, 'md:w-80')}>
      <div className="flex shrink-0 items-center justify-between gap-2 border-b border-border px-4 py-3.5">
        <Button
          variant="ghost"
          size="icon-lg"
          onClick={onClose}
          aria-label={t('messages.backToInbox')}
          className="-my-1.5 -ml-2 md:hidden"
        >
          <ArrowLeft className="size-5" />
        </Button>
        <span className="min-w-0 flex-1 truncate font-heading text-base font-medium text-foreground">{headerName}</span>
        <Button
          variant="ghost"
          size="icon-lg"
          onClick={onCloseChat}
          aria-label={t('messages.close')}
          className="-my-1.5 -mr-2 md:hidden"
        >
          <X className="size-5" />
        </Button>
        <Button
          variant="ghost"
          size="icon-xs"
          onClick={onClose}
          aria-label={t('messages.close')}
          className="max-md:hidden"
        >
          <X className="size-4" />
        </Button>
      </div>

      <ScrollArea className="min-h-0 flex-1">
        <div className="flex w-full flex-col gap-2.5 p-4">
          {isLoading && (
            <div className="px-4 py-10 text-center text-xs tracking-wide text-primary">
              {t('messages.loading')}
            </div>
          )}

          {isError && !isLoading && (
            <div className="px-4 py-10 text-center text-sm italic text-destructive">
              {t('messages.error')}
            </div>
          )}

          {!isLoading && !isError &&
            thread.map(message => (
              <MessageBubble
                key={message.id}
                message={message}
                mine={message.senderId === currentUserId}
              />
            ))}

          <div ref={endRef} />
        </div>
      </ScrollArea>

      <div className="shrink-0 border-t border-border px-3.5 py-3">
        {draft.notSent && (
          <p role="alert" className="mb-2 text-sm text-destructive">
            {t('messages.notSent')}
          </p>
        )}
        <div className="flex items-end gap-2">
          <Textarea
            value={draft.text}
            onChange={e => {
              const text = e.target.value
              onDraftChange(current => ({ ...current, text }))
            }}
            onKeyDown={e => {
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault()
                handleSend()
              }
            }}
            placeholder={t('messages.inputPlaceholder')}
            rows={1}
            className="max-h-24 min-h-9 flex-1 resize-none"
          />
          <Button
            size="sm"
            onClick={handleSend}
            disabled={!draft.text.trim() || isSending}
            className="h-9 shrink-0"
          >
            {isSending ? t('messages.sending') : t('messages.send')}
          </Button>
        </div>
      </div>
    </div>
  )
}

export default function ChatWidget() {
  const { user } = useAuth()

  // Keyed by the collector, so the drafts go with their session and the next one on the tab sees none of them (#257).
  return user ? <CollectorChat key={user.id} /> : null
}

function CollectorChat() {
  const { t } = useTranslation()
  const [drafts, setDrafts] = useState<Record<string, ChatDraft>>({})
  const { inboxOpen, toggleInbox, closeInbox, activeUserId, openChat, closeChat } = useChat()

  const { data: inbox = [] } = useQuery({
    queryKey: ['inbox'],
    queryFn: getInbox,
    staleTime: 30_000,
    refetchInterval: 30_000,
  })

  const totalUnread = inbox.reduce((sum, c) => sum + c.unreadCount, 0)

  return (
    <div
      className={cn(
        'pointer-events-none fixed right-5 bottom-0 z-[1000] flex items-end gap-3',
        // The chat lies above the site's menu, so while the menu is open an open chat steps aside, as it is (#277).
        inboxOpen && 'max-md:inset-x-0 [body:has([data-site-menu][data-state=open])_&]:invisible',
      )}
    >
      {inboxOpen && activeUserId && (
        <ChatWindow
          key={activeUserId}
          userId={activeUserId}
          draft={drafts[activeUserId] ?? EMPTY_DRAFT}
          onDraftChange={change =>
            setDrafts(current => ({ ...current, [activeUserId]: change(current[activeUserId] ?? EMPTY_DRAFT) }))
          }
          onClose={closeChat}
          onCloseChat={closeInbox}
        />
      )}

      {inboxOpen && (
        <InboxPanel onSelect={openChat} onClose={closeInbox} selectedUserId={activeUserId} />
      )}

      <Button
        size="icon"
        onClick={toggleInbox}
        aria-label={t('messages.title')}
        className={cn(
          'pointer-events-auto relative mb-5 size-[52px] rounded-full shadow-2xl',
          inboxOpen && 'max-md:hidden',
        )}
      >
        {inboxOpen ? <X className="size-6" /> : <MessageCircle className="size-6" />}
        {totalUnread > 0 && (
          <Badge
            variant="destructive"
            className="pointer-events-none absolute -top-1 -right-1 min-w-5 justify-center rounded-full bg-destructive px-1 text-[10px] text-white dark:bg-destructive"
          >
            {totalUnread > 99 ? '99+' : totalUnread}
          </Badge>
        )}
      </Button>
    </div>
  )
}
