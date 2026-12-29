/**
 * The brand to show beside a product's name, or null when there is none to show.
 * - The catalog's names often leave the brand out ("16 Year Old"), so a name alone may not say whose bottle it is (#159).
 * - Some names already start with it ("Aperol", "Jameson 18 Year Old"), and then the brand would show twice (#181).
 *   Case is ignored, as in the API's notifications (`BottleNotificationName`, #179).
 * - Where the page shows the distillery beside the name, give it as `distilleryName`: a brand that is the distillery's
 *   name is then left out too (#298).
 */
export function brandToShow(name: string | null, brand: string | null, distilleryName: string | null = null): string | null {
  if (!brand || brand === distilleryName) return null
  return name?.toLowerCase().startsWith(brand.toLowerCase()) ? null : brand
}

/** A product with its brand in front, "Lagavulin · 16 Year Old", when `brandToShow` has one to show (#159, #181, #298). */
export function withBrand(name: string | null, brand: string | null, distilleryName: string | null = null): string {
  return [brandToShow(name, brand, distilleryName), name].filter(Boolean).join(' · ')
}
