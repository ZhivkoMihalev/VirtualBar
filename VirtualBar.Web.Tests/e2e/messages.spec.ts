import {
  api,
  test,
  expect,
  FLOW_TIMEOUT,
  bg,
  card,
  chatMessage,
  chatToggle,
  notification,
  openNotifications,
  registerCollector,
  uniqueName,
} from './support'

/**
 * Direct messages through the floating chat widget: starting a conversation from a public bar or from a wish in the
 * marketplace, the unread count, reading a thread (which marks it read) and replying, and the chat on a phone.
 */
test.describe('Messages', () => {
  test.describe.configure({ timeout: FLOW_TIMEOUT })

  test('a collector writes from a public bar; the recipient reads it in the inbox and replies', async ({
    openAs,
  }) => {
    const [sender, recipient] = await Promise.all([registerCollector('sender'), registerCollector('recipient')])
    // Short enough for the inbox preview, which cuts at 40 characters.
    const hello = `Hello from ${sender.displayName}`
    const reply = `Reply to ${sender.displayName}`

    const senderPage = await openAs(sender)
    await senderPage.goto(`/bar/${recipient.id}`)
    await senderPage.getByRole('button', { name: bg.messages.sendMessage, exact: true }).click()
    const senderComposer = senderPage.getByPlaceholder(bg.messages.inputPlaceholder)
    await senderComposer.fill(hello)
    await senderComposer.press('Enter')
    await expect(chatMessage(senderPage, hello)).toBeVisible()
    await expect(senderComposer).toHaveValue('')

    const recipientPage = await openAs(recipient)
    await recipientPage.goto('/')
    const toggle = chatToggle(recipientPage)
    await expect(toggle.locator('[data-slot="badge"]')).toHaveText('1')

    await toggle.click()
    const conversation = recipientPage.getByRole('button', { name: new RegExp(sender.displayName) })
    await expect(conversation).toContainText(hello)
    await expect(conversation.locator('[data-slot="badge"]')).toHaveText('1')

    await conversation.click()
    await expect(chatMessage(recipientPage, hello)).toBeVisible()
    // Viewing the thread marks it read.
    await expect(conversation.locator('[data-slot="badge"]')).toHaveCount(0)
    await expect(toggle.locator('[data-slot="badge"]')).toHaveCount(0)

    await recipientPage.getByPlaceholder(bg.messages.inputPlaceholder).fill(reply)
    await recipientPage.getByRole('button', { name: bg.messages.send, exact: true }).click()
    await expect(chatMessage(recipientPage, reply)).toBeVisible()
    await expect(conversation).toContainText(`${bg.messages.you}: ${reply}`)

    await senderPage.reload()
    await expect(chatToggle(senderPage).locator('[data-slot="badge"]')).toHaveText('1')
    await chatToggle(senderPage).click()
    await senderPage.getByRole('button', { name: new RegExp(recipient.displayName) }).click()
    await expect(chatMessage(senderPage, reply)).toBeVisible()
    await expect(chatMessage(senderPage, hello)).toBeVisible()
  })

  /** The conversation stood to the left of the inbox, so on a phone it opened off the screen (#262). */
  test('on a phone the conversation and the inbox each take the screen in turn', async ({ openAs }) => {
    const [reader, writer] = await Promise.all([registerCollector('reader'), registerCollector('writer')])
    const hello = `Hello from ${writer.displayName}`
    await api(writer, 'POST', '/messages', { receiverId: reader.id, content: hello })

    const page = await openAs(reader)
    await page.setViewportSize({ width: 390, height: 844 })
    await page.goto(`/bar/${writer.id}`)
    const field = page.getByPlaceholder(bg.messages.inputPlaceholder)
    const send = page.getByRole('button', { name: bg.messages.send, exact: true })
    const back = page.getByRole('button', { name: bg.messages.backToInbox })
    const close = page.getByRole('button', { name: bg.messages.close })
    const inInbox = page.getByRole('button', { name: new RegExp(writer.displayName) })

    await page.getByRole('button', { name: bg.messages.sendMessage, exact: true }).click()
    // The widths of small, usual and large phones, and a phone held sideways, lower than the panel.
    for (const [width, height] of [[360, 640], [390, 844], [430, 932], [667, 375]]) {
      await test.step(`${width} × ${height}: the whole conversation is on the screen`, async () => {
        await page.setViewportSize({ width, height })
        for (const part of [chatMessage(page, hello), field, send, back, close]) {
          await expect(part).toBeInViewport({ ratio: 1 })
        }
        await expect(inInbox).toBeHidden()
        // The round button would lie over the send button.
        await expect(chatToggle(page)).toBeHidden()
        // The panel reaches both sides of the screen: its outer buttons stand right next to them.
        const [left, right] = [(await back.boundingBox())!, (await close.boundingBox())!]
        expect(left.x).toBeLessThan(16)
        expect(width - (right.x + right.width)).toBeLessThan(16)
      })
    }

    await page.setViewportSize({ width: 390, height: 844 })
    await field.fill('Is it still for sale?')
    await back.click()
    await expect(inInbox).toBeInViewport({ ratio: 1 })
    await expect(close).toBeInViewport({ ratio: 1 })
    await expect(field).toBeHidden()

    // The unfinished text waits in its conversation.
    await inInbox.click()
    await expect(field).toHaveValue('Is it still for sale?')
    await field.press('Enter')
    await expect(chatMessage(page, 'Is it still for sale?')).toBeInViewport({ ratio: 1 })

    await close.click()
    await expect(field).toBeHidden()
    await expect(inInbox).toBeHidden()
    await expect(chatToggle(page)).toBeInViewport({ ratio: 1 })
  })

  /**
   * The lists grew with their longest line and the panel cut off the rest: the time and the unread count of the row,
   * and every message of the reader's own (#267).
   */
  test('a long name, a long message and a long link stay inside the chat', async ({ openAs }) => {
    const [reader, writer] = await Promise.all([registerCollector('reader'), registerCollector('writer')])
    const link = `https://example.com/${'a'.repeat(90)}`
    await api(writer, 'PUT', '/users/me', { displayName: `Constantine Alexander Montgomery ${writer.displayName}` })
    await api(writer, 'POST', '/messages', { receiverId: reader.id, content: link })
    await api(reader, 'POST', '/messages', { receiverId: writer.id, content: 'My own answer' })
    const last = 'Is the bottle still for sale? I can come and see it tomorrow.'
    await api(writer, 'POST', '/messages', { receiverId: reader.id, content: last })

    const page = await openAs(reader)
    await page.goto('/')
    const row = page.getByRole('button', { name: new RegExp(writer.displayName) })
    for (const [width, height] of [[1280, 720], [360, 640]]) {
      await test.step(`the inbox at ${width} px`, async () => {
        await page.setViewportSize({ width, height })
        if (await row.isHidden()) await chatToggle(page).click()
        await expect(row.locator('[data-slot="badge"]')).toHaveText('2')
        for (const part of [row, row.locator('[data-slot="badge"]'), row.getByText(/\d:\d\d/)]) {
          await expect(part).toBeInViewport({ ratio: 1 })
        }
      })
    }

    // Opening the conversation reads it, so the unread count is gone from here on.
    await row.click()
    for (const [width, height] of [[360, 640], [1280, 720]]) {
      await test.step(`the conversation at ${width} px`, async () => {
        await page.setViewportSize({ width, height })
        for (const text of [link, 'My own answer', last]) {
          await chatMessage(page, text).scrollIntoViewIfNeeded()
          await expect(chatMessage(page, text)).toBeInViewport({ ratio: 1 })
        }
        // The link breaks inside its bubble instead of running over the edge of it.
        expect(await chatMessage(page, link).evaluate(el => el.scrollWidth - el.clientWidth)).toBe(0)
      })
    }
  })

  /** The notifications use the same list as the chat (#267). */
  test('a name without a space stays inside the notifications', async ({ openAs }) => {
    const [reader, writer] = await Promise.all([registerCollector('reader'), registerCollector('writer')])
    const name = writer.displayName.replace('-', '').padEnd(80, 'x')
    await api(writer, 'PUT', '/users/me', { displayName: name })
    await api(writer, 'POST', '/messages', { receiverId: reader.id, content: 'Hello' })

    const page = await openAs(reader)
    await page.goto('/')
    await openNotifications(page)
    const item = notification(page, name, bg.notifications.newMessage)
    await expect(item).toBeInViewport({ ratio: 1 })
    await expect(item.getByText(name)).toBeInViewport({ ratio: 1 })
  })

  /**
   * The list was 469 px high whatever the room around the bell, so on a phone its newest or its last notifications
   * were off the screen (#270). The menu stayed open behind the conversation, and the first tap on the message field
   * only closed it (#272).
   */
  test('on a phone the whole notification list is on the screen, and a notification opens a conversation to write in', async ({
    openAs,
  }) => {
    const [reader, writer] = await Promise.all([registerCollector('reader'), registerCollector('writer')])
    for (let i = 1; i <= 12; i++) {
      await api(writer, 'POST', '/messages', { receiverId: reader.id, content: `Message ${i}` })
    }

    const page = await openAs(reader)
    const menu = page.getByRole('button', { name: 'Toggle menu' })
    const bell = page.getByRole('button', { name: bg.notifications.title, exact: true })
    const items = notification(page, writer.displayName, bg.notifications.newMessage)
    for (const [width, height] of [[844, 390], [320, 568], [375, 667], [390, 844], [360, 640]]) {
      await test.step(`${width} × ${height}`, async () => {
        await page.setViewportSize({ width, height })
        await page.goto('/')
        // The bell is in the menu on a phone and in the bar on a wider screen.
        await expect(menu.or(bell)).toBeVisible()
        if (await menu.isVisible()) await menu.click()
        await openNotifications(page)

        await expect(items).toHaveCount(12)
        await expect(page.locator('[data-slot="popover-content"]')).toBeInViewport({ ratio: 1 })
        await expect(page.getByRole('button', { name: bg.notifications.markAllRead })).toBeInViewport({ ratio: 1 })
        await expect(items.first()).toBeInViewport({ ratio: 1 })
        await items.last().scrollIntoViewIfNeeded()
        await expect(items.last()).toBeInViewport({ ratio: 1 })
      })
    }

    await items.last().click()
    const field = page.getByPlaceholder(bg.messages.inputPlaceholder)
    await expect(field).toBeInViewport({ ratio: 1 })
    await field.click()
    await page.keyboard.type('One tap is enough')
    await expect(field).toHaveValue('One tap is enough')
  })

  test('a seller answers a wish from the marketplace, and the notification opens the conversation', async ({
    openAs,
  }) => {
    const [wisher, seller] = await Promise.all([registerCollector('wisher'), registerCollector('seller')])
    const wishName = uniqueName('Wish')
    const wish = await api<{ id: string }>(wisher, 'POST', '/wishlist', { bottleName: wishName, category: 'Cognac' })

    try {
      const sellerPage = await openAs(seller)
      await sellerPage.goto('/marketplace')
      await sellerPage.getByRole('tab', { name: bg.marketplace.tabSearch }).click()
      await card(sellerPage, wishName).getByRole('button', { name: bg.wishList.contactBtn }).click()

      const contact = sellerPage.getByRole('dialog', { name: bg.wishList.contactTitle })
      await expect(contact.getByRole('textbox')).toHaveValue(bg.wishList.contactDefaultMessage)
      await contact.getByRole('button', { name: bg.wishList.contactSend, exact: true }).click()
      await expect(contact).toHaveCount(0)
      // Sending opens the conversation in the chat widget.
      await expect(chatMessage(sellerPage, bg.wishList.contactDefaultMessage)).toBeVisible()

      const wisherPage = await openAs(wisher)
      await wisherPage.goto('/')
      await openNotifications(wisherPage)
      await notification(wisherPage, seller.displayName, bg.notifications.newMessage).click()
      await expect(chatMessage(wisherPage, bg.wishList.contactDefaultMessage)).toBeVisible()
      await expect(chatToggle(wisherPage).locator('[data-slot="badge"]')).toHaveCount(0)
    } finally {
      // A category-only wish matches every Cognac listed later: leave none behind.
      await api(wisher, 'DELETE', `/wishlist/${wish.id}`)
    }
  })
})
