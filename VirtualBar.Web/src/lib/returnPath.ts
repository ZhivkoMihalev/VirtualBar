/**
 * The page a login link asked to come back to (#215): the auction page sends a visitor to `/login` with
 * `state: { from: '/auction/<id>' }`. After the login the browser goes one step back to it (#285), so `from` must be the
 * page the link stands on, and the link must not use `replace`. Only a path of this app counts: it starts with one `/`,
 * so a state holding another site's address (`//evil.example`, `https://…`) is ignored. Null when there is none.
 */
export function returnPath(state: unknown): string | null {
  if (typeof state !== 'object' || state === null || !('from' in state)) return null
  const from = (state as { from: unknown }).from
  if (typeof from !== 'string' || !from.startsWith('/') || from.startsWith('//') || from.startsWith('/\\')) return null
  return from
}
