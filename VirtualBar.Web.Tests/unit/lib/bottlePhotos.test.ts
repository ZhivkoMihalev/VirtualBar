import { describe, expect, it } from 'vitest'
import { MAX_PHOTO_BYTES, MAX_WISH_IMAGE_BYTES, arePhotos, isOnSale, isPhotoRequired, orderedPhotos } from '@/lib/bottlePhotos'
import { bottle, bottlePhoto } from '../fixtures/bottles'
import { apiError, networkError } from '../testUtils'

describe('bottlePhotos (#237)', () => {
  it('puts the cover first, then the gallery order', () => {
    const third = bottlePhoto({ sortOrder: 3 })
    const cover = bottlePhoto({ isPrimary: true, sortOrder: 2 })
    const first = bottlePhoto({ sortOrder: 1 })
    const images = [third, cover, first]

    expect(orderedPhotos(images)).toEqual([cover, first, third])
    // The bottle's own list stays as the API sent it.
    expect(images).toEqual([third, cover, first])
  })

  it.each([
    ['a JPEG, a PNG and a WebP', [new File(['1'], 'a.jpg', { type: 'image/jpeg' }), new File(['1'], 'b.png', { type: 'image/png' }), new File(['1'], 'c.webp', { type: 'image/webp' })], true],
    ['a GIF', [new File(['1'], 'a.gif', { type: 'image/gif' })], false],
    ['a photo over 10 MB', [new File([new Uint8Array(MAX_PHOTO_BYTES + 1)], 'big.png', { type: 'image/png' })], false],
    ['a photo of exactly 10 MB', [new File([new Uint8Array(MAX_PHOTO_BYTES)], 'max.png', { type: 'image/png' })], true],
  ])('takes %s: %s', (_, files, expected) => {
    expect(arePhotos(files)).toBe(expected)
  })

  it.each([
    ['exactly its 5 MB', MAX_WISH_IMAGE_BYTES, true],
    ['over its 5 MB', MAX_WISH_IMAGE_BYTES + 1, false],
  ])("takes the image of a wish of %s (%i bytes): %s (#297)", (_, bytes, expected) => {
    const file = new File([new Uint8Array(bytes)], 'wish.png', { type: 'image/png' })

    expect(arePhotos([file], MAX_WISH_IMAGE_BYTES)).toBe(expected)
  })

  it.each([
    ['listed', { isForSale: true }, true],
    ['in a running auction', { auctionId: 'auction-1' }, true],
    ['in the bar only', {}, false],
  ])('calls a bottle %s on sale: %s', (_, overrides, expected) => {
    expect(isOnSale(bottle(overrides))).toBe(expected)
  })

  it.each([
    ['a 409 PhotoRequired', apiError(409, { error: 'English text', reason: 'PhotoRequired' }), true],
    ['a 409 with another reason', apiError(409, { error: 'English text', reason: 'NoBottleLeft' }), false],
    ['a 400 without a reason', apiError(400, { error: 'English text' }), false],
    ['a network error', networkError(), false],
    ['an error that is not a request', new Error('boom'), false],
  ])('reads %s as the API asking for a photo: %s', (_, error, expected) => {
    expect(isPhotoRequired(error)).toBe(expected)
  })
})
