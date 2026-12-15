import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import LanguageSwitcher from '@/components/LanguageSwitcher'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { BRAND_FULL } from '@/lib/brand'

interface AuthLayoutProps {
  /** The card's heading. Login and register leave it out: the logo above the card names the site (#251). */
  title?: string
  subtitle: string
  children: ReactNode
  footer: ReactNode
}

export default function AuthLayout({ title, subtitle, children, footer }: AuthLayoutProps) {
  const { t } = useTranslation()
  return (
    <div className="flex min-h-screen items-center justify-center px-4 py-10">
      <div className="w-full max-w-md">
        <div className="mb-2 flex justify-end">
          <LanguageSwitcher />
        </div>
        {/* The full logo, linked to the home page: these pages have no menu (#251) */}
        <Link to="/" className="mx-auto mb-6 block w-56 sm:w-64">
          <img src={BRAND_FULL} alt={t('nav.brand')} className="w-full" />
        </Link>
        <Card className="[--card-spacing:--spacing(6)]">
          <CardHeader className="text-center">
            {title && <CardTitle className="text-2xl font-semibold">{title}</CardTitle>}
            <CardDescription className="text-sm">{subtitle}</CardDescription>
          </CardHeader>
          <CardContent>
            {children}
            <div className="mt-6 text-center text-sm text-muted-foreground">{footer}</div>
          </CardContent>
        </Card>
      </div>
    </div>
  )
}
