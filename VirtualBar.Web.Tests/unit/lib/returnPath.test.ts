import { describe, expect, it } from 'vitest'
import { returnPath } from '@/lib/returnPath'

describe('returnPath (#215)', () => {
  it('reads the page a login link asked to come back to', () => {
    expect(returnPath({ from: '/auction/abc' })).toBe('/auction/abc')
  })

  it.each([
    ['no state', null],
    ['a state without from', { other: '/x' }],
    ['a from that is not text', { from: 42 }],
    ['a relative path', { from: 'auction/abc' }],
    ['another site', { from: 'https://evil.example/' }],
    ['another site without a scheme', { from: '//evil.example/' }],
    ['a backslash the browser reads as another site', { from: '/\\evil.example/' }],
  ])('ignores %s', (_, state) => {
    expect(returnPath(state)).toBeNull()
  })
})
