/**
 * Dates in the language of the interface, never the browser's (#152): Bulgarian "15.12.2026 г.", English
 * "15 Dec 2026". Pass the `i18n.language` of the component's `useTranslation()`, so the date changes as soon as the
 * language switch does.
 */

/** "15.12.2026 г." / "15 Dec 2026": the date of most pages. */
const MEDIUM_DATE: Intl.DateTimeFormatOptions = { dateStyle: 'medium' }

/** "15 декември 2026 г." / "15 December 2026": the date of a news post. */
export const LONG_DATE: Intl.DateTimeFormatOptions = { dateStyle: 'long' }

/** "18:05" in both languages. */
const TIME_OF_DAY: Intl.DateTimeFormatOptions = { hour: '2-digit', minute: '2-digit' }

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
