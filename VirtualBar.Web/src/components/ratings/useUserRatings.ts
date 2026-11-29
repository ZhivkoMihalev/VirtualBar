import { useQuery } from '@tanstack/react-query'
import { getUserRatings } from '../../api/usersApi'

/**
 * A collector's shown deal ratings, first page (#128). The bar and the bottle panel share the query, so opening a
 * listing on a bar sends no second request. Only for a logged-in collector: the API answers a visitor 401, which the
 * client would turn into a redirect to the login page.
 */
export function useUserRatings(userId: string, enabled: boolean) {
  return useQuery({
    queryKey: ['ratings', userId],
    queryFn: () => getUserRatings(userId),
    enabled,
  })
}
