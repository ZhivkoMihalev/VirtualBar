import { describe, expect, it } from 'vitest'
import { formatDate, formatNumber, formatTime, localeOf, ONE_DECIMAL, TWO_DECIMALS } from '@/lib/localeFormat'
import { setBrowserLocale } from '../testUtils'

/** Midday UTC, so the date is the same in every time zone a test machine may be in. */
const DAY = '2026-12-15T12:00:00Z'

/** Dates and times in the language of the interface, never the browser's (#152). */
describe('localeFormat — dates in the language of the interface (#152)', () => {
  it('writes a Bulgarian date for the Bulgarian interface on a browser set to English', () => {
    setBrowserLocale('en-US')

    expect(formatDate(DAY, 'bg')).toBe('15.12.2026 г.')
    expect(formatDate(DAY, 'bg', { dateStyle: 'long' })).toBe('15 декември 2026 г.')
  })

  it('writes an English date for the English interface on a browser set to Bulgarian', () => {
    setBrowserLocale('bg-BG')

    expect(formatDate(DAY, 'en')).toBe('15 Dec 2026')
    expect(formatDate(DAY, 'en', { dateStyle: 'long' })).toBe('15 December 2026')
  })

  it('writes the time of day on a 24-hour clock in both languages, on a browser set to English', () => {
    setBrowserLocale('en-US')
    const evening = new Date(2026, 11, 15, 18, 5)

    expect(formatTime(evening, 'bg')).toBe('18:05')
    expect(formatTime(evening, 'en')).toBe('18:05')
  })

  it('reads the interface language as i18n does: English for any English, Bulgarian for anything else', () => {
    expect(localeOf('bg')).toBe('bg-BG')
    expect(localeOf('en')).toBe('en-GB')
    expect(localeOf('en-US')).toBe('en-GB')
    expect(localeOf('de')).toBe('bg-BG')
    expect(localeOf(undefined)).toBe('bg-BG')
  })
})

/** Bulgarian groups thousands with a no-break space. */
const NBSP = '\u00a0'

/** Prices, scores and alcohol content in the language of the interface, never the browser's (#171). */
describe('localeFormat — numbers in the language of the interface (#171)', () => {
  it('writes a Bulgarian number for the Bulgarian interface on a browser set to English', () => {
    setBrowserLocale('en-US')

    expect(formatNumber(12345.5, 'bg')).toBe(`12${NBSP}345,5`)
    expect(formatNumber(46.3, 'bg')).toBe('46,3')
    expect(formatNumber(85, 'bg', ONE_DECIMAL)).toBe('85,0')
    expect(formatNumber(12345.5, 'bg', TWO_DECIMALS)).toBe(`12${NBSP}345,50`)
  })

  it('writes an English number for the English interface on a browser set to Bulgarian', () => {
    setBrowserLocale('bg-BG')

    expect(formatNumber(12345.5, 'en')).toBe('12,345.5')
    expect(formatNumber(46.3, 'en')).toBe('46.3')
    expect(formatNumber(85, 'en', ONE_DECIMAL)).toBe('85.0')
    expect(formatNumber(12345.5, 'en', TWO_DECIMALS)).toBe('12,345.50')
  })

  it('keeps up to three decimals and drops trailing zeros when no options are given', () => {
    expect(formatNumber(85.25, 'bg')).toBe('85,25')
    expect(formatNumber(90, 'bg')).toBe('90')
  })
})
