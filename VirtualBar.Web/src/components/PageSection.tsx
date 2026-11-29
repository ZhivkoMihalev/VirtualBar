import type { ReactNode } from 'react'

/** A titled section of a public page (the product page, the distillery page): a small caps heading over its content. */
export default function PageSection({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-10">
      <h2 className="mb-4 text-xs font-medium uppercase tracking-widest text-muted-foreground">{title}</h2>
      {children}
    </section>
  )
}
