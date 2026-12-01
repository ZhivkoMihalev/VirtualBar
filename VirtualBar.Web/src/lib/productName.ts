/**
 * The brand to show beside a product's name, or null when there is none to show.
 * - The catalog's names often leave the brand out ("16 Year Old"), so a name alone may not say whose bottle it is (#159).
 * - Some names already start with it ("Aperol", "Jameson 18 Year Old"), and then the brand would show twice (#181).
 *   Case is ignored, as in the API's notifications (`BottleNotificationName`, #179).
 */
export function brandToShow(name: string | null, brand: string | null): string | null {
  if (!brand) return null
  return name?.toLowerCase().startsWith(brand.toLowerCase()) ? null : brand
}

/** A product with its brand in front, "Lagavulin · 16 Year Old", unless the name already starts with it (#159, #181). */
export function withBrand(name: string | null, brand: string | null): string {
  return [brandToShow(name, brand), name].filter(Boolean).join(' · ')
}
