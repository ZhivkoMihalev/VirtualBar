export const EMAIL_REGEX = /^[^\s@]+@[^\s@]+\.[^\s@]+$/

export const PASSWORD_REGEX = /^(?=.*[A-Z])(?=.*\d).+$/

/**
 * The part of i18next's `t` a form schema uses: a key, and values for its placeholders. Two signatures, not one with
 * optional values: since i18next 27, `t` takes no `undefined` in place of its options, so a type with `values?` no
 * longer accepts it.
 */
export interface TFn {
  (key: string): string
  (key: string, values: Record<string, string | number>): string
}
