/**
 * Dates (#152) and numbers (#171) in the language of the interface, never the browser's: Bulgarian "15.12.2026 г." and
 * "12 345,5", English "15 Dec 2026" and "12,345.5". Pass the `i18n.language` of the component's `useTranslation()`, so
 * the text changes as soon as the language switch does.
 */

/** "15.12.2026 г." / "15 Dec 2026": the date of most pages. */
const MEDIUM_DATE: Intl.DateTimeFormatOptions = { dateStyle: 'medium' }

/** "15 декември 2026 г." / "15 December 2026": the date of a news post. */
export const LONG_DATE: Intl.DateTimeFormatOptions = { dateStyle: 'long' }

/** "18:05" in both languages. */
const TIME_OF_DAY: Intl.DateTimeFormatOptions = { hour: '2-digit', minute: '2-digit' }

/** "85,5" / "85.5" with exactly one decimal, "85,0" too: an average score or rating. */
export const ONE_DECIMAL: Intl.NumberFormatOptions = { minimumFractionDigits: 1, maximumFractionDigits: 1 }

/** "12 345,50" / "12,345.50": a price with both its cents. */
export const TWO_DECIMALS: Intl.NumberFormatOptions = { minimumFractionDigits: 2, maximumFractionDigits: 2 }

/**
 * The locale of an interface language, read as i18n reads it: English for any English, Bulgarian (the default
 * language) for anything else. English is British: "15 Dec 2026" and "18:05", never "Dec 15" or "6:05 PM".
 */
export function localeOf(language: string | undefined): 'bg-BG' | 'en-GB' {
  return language?.startsWith('en') ? 'en-GB' : 'bg-BG'
}

/** A date in the interface's language; `options` changes its style, e.g. `LONG_DATE`. */
export function formatDate(
  value: string | Date,
  language: string | undefined,
  options: Intl.DateTimeFormatOptions = MEDIUM_DATE,
): string {
  return new Date(value).toLocaleDateString(localeOf(language), options)
}

/** The time of day in the interface's language, on a 24-hour clock in both. */
export function formatTime(value: string | Date, language: string | undefined): string {
  return new Date(value).toLocaleTimeString(localeOf(language), TIME_OF_DAY)
}

/**
 * A number in the interface's language: "12 345,5" / "12,345.5", "46,3" / "46.3". With no `options` it keeps up to
 * three decimals and drops trailing zeros; `ONE_DECIMAL` or `TWO_DECIMALS` fix the count.
 */
export function formatNumber(value: number, language: string | undefined, options?: Intl.NumberFormatOptions): string {
  return value.toLocaleString(localeOf(language), options)
}

/** U+00A0: a space a line never breaks at. */
const NO_BREAK_SPACE = '\u00a0'

/**
 * A price as the app writes one: the currency, then the amount in the interface's language ("EUR 1 250" / "EUR 1,250").
 * A no-break space joins them, so a line never breaks between "EUR" and the amount (#241). Without a currency, only
 * the amount; `options` as for `formatNumber`, e.g. `TWO_DECIMALS`.
 */
export function formatMoney(
  amount: number,
  currency: string | null | undefined,
  language: string | undefined,
  options?: Intl.NumberFormatOptions,
): string {
  const number = formatNumber(amount, language, options)
  return currency ? `${currency}${NO_BREAK_SPACE}${number}` : number
}
