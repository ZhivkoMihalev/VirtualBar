import { describe, expect, it } from 'vitest'
import { brandToShow, withBrand } from '@/lib/productName'

/** A product's name with its brand (#159), but never the brand twice (#181). */
describe('productName', () => {
  it('puts the brand in front of a name that leaves it out (#159)', () => {
    expect(brandToShow('16 Year Old', 'Lagavulin')).toBe('Lagavulin')
    expect(withBrand('16 Year Old', 'Lagavulin')).toBe('Lagavulin · 16 Year Old')
  })

  it('leaves out a brand the name already starts with (#181)', () => {
    expect(brandToShow('Aperol', 'Aperol')).toBeNull()
    expect(withBrand('Aperol', 'Aperol')).toBe('Aperol')
    expect(withBrand('Jameson 18 Year Old', 'Jameson')).toBe('Jameson 18 Year Old')
  })

  it('ignores case, as the notifications do (#179, #181)', () => {
    expect(withBrand('Roku Gin', 'roku gin')).toBe('Roku Gin')
    expect(withBrand('Jägermeister', 'JÄGERMEISTER')).toBe('Jägermeister')
  })

  it('keeps a brand the name has elsewhere than at its start', () => {
    expect(withBrand('Special Release Lagavulin', 'Lagavulin')).toBe('Lagavulin · Special Release Lagavulin')
  })

  it('leaves out a brand that is the distillery shown beside the name, and keeps any other (#298)', () => {
    expect(brandToShow('16 Year Old', 'Lagavulin', 'Lagavulin')).toBeNull()
    expect(withBrand('16 Year Old', 'Lagavulin', 'Lagavulin')).toBe('16 Year Old')
    expect(withBrand('Black Label', 'Johnnie Walker', 'Cameronbridge')).toBe('Johnnie Walker · Black Label')
    expect(withBrand('Vida', 'Del Maguey', null)).toBe('Del Maguey · Vida')
  })

  it('gives the name alone with no brand, and the brand alone with no name', () => {
    expect(brandToShow('16 Year Old', null)).toBeNull()
    expect(withBrand('16 Year Old', null)).toBe('16 Year Old')
    expect(brandToShow(null, 'Lagavulin')).toBe('Lagavulin')
    expect(withBrand(null, 'Lagavulin')).toBe('Lagavulin')
    expect(withBrand(null, null)).toBe('')
  })
})
