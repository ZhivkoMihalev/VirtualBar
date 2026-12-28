import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Menu } from 'lucide-react'
import { useAuth } from '../contexts/useAuth'
import { useChat } from '../contexts/useChat'
import LanguageSwitcher from './LanguageSwitcher'
import NotificationBell from './NotificationBell'
import Avatar from './Avatar'
import { BRAND_HORIZONTAL } from '@/lib/brand'
import { keepFocusElsewhere } from '@/lib/focus'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Separator } from '@/components/ui/separator'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import {
  Sheet,
  SheetClose,
  SheetContent,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from '@/components/ui/sheet'

/**
 * From which width the whole row fits (#268); below it the menu button takes its place. A collector has three links,
 * the bell and the account menu more than a visitor, and an administrator two links more, so the row needs about 905,
 * 1100 and 1240 px in Bulgarian, plus the collector's name, which is cut to the room that is left.
 */
const ROW_FROM = {
  visitor: { row: 'lg:flex', menu: 'lg:hidden' },
  collector: { row: 'xl:flex', menu: 'xl:hidden' },
  admin: { row: 'min-[1360px]:flex', menu: 'min-[1360px]:hidden' },
}

export default function NavBar() {
  const { t } = useTranslation()
  const { user, isAuthenticated, logout } = useAuth()
  const { openInbox, toggleInbox } = useChat()
  const navigate = useNavigate()
  const [menuOpen, setMenuOpen] = useState(false)
  const from = ROW_FROM[!isAuthenticated ? 'visitor' : user?.isAdmin ? 'admin' : 'collector']

  // "ИЗХОД" ends the session and opens the login page. That page used to come from a full reload, which a refused
  // logout request set off by accident (#246).
  const logOut = () => {
    logout()
    navigate('/login')
  }

  return (
    <div className="sticky top-0 z-40">
      <nav className="flex h-16 items-center justify-between gap-4 border-b border-border bg-background/95 px-6 backdrop-blur">
        {/* Logo: the emblem and the name side by side (#251) */}
        <Link to="/" className="flex shrink-0 items-center">
          <img src={BRAND_HORIZONTAL} alt={t('nav.brand')} className="h-9 w-auto sm:h-11" />
        </Link>

        {/* Desktop center links */}
        <div
          className={cn('hidden flex-1 shrink-0 items-center justify-center', user?.isAdmin ? 'gap-1' : 'gap-2', from.row)}
        >
          <Button asChild variant="ghost" size="sm">
            <Link to="/">{t('nav.home')}</Link>
          </Button>
          <Button asChild variant="ghost" size="sm">
            <Link to="/browse">{t('nav.browse')}</Link>
          </Button>
          <Button asChild variant="ghost" size="sm">
            <Link to="/catalog">{t('nav.catalog')}</Link>
          </Button>
          <Button asChild variant="ghost" size="sm">
            <Link to="/marketplace">{t('nav.marketplace')}</Link>
          </Button>
          <Button asChild variant="ghost" size="sm">
            <Link to="/auctions">{t('nav.auctions')}</Link>
          </Button>
          {isAuthenticated && (
            <Button asChild variant="ghost" size="sm">
              <Link to="/dashboard">{t('nav.myBar')}</Link>
            </Button>
          )}
          {isAuthenticated && (
            <Button asChild variant="ghost" size="sm">
              <Link to="/offers">{t('nav.offers')}</Link>
            </Button>
          )}
          {isAuthenticated && (
            <Button variant="ghost" size="sm" onClick={toggleInbox}>
              {t('nav.messages')}
            </Button>
          )}
          {user?.isAdmin && (
            <Button asChild variant="ghost" size="sm">
              <Link to="/admin/product-requests">{t('nav.productRequests')}</Link>
            </Button>
          )}
          {user?.isAdmin && (
            <Button asChild variant="ghost" size="sm">
              <Link to="/admin/barcodes">{t('nav.productBarcodes')}</Link>
            </Button>
          )}
        </div>

        {/* Desktop right slot */}
        <div className={cn('hidden min-w-0 items-center gap-2', from.row)}>
          {isAuthenticated ? (
            <>
              <NotificationBell />
              <LanguageSwitcher />
              <DropdownMenu>
                <DropdownMenuTrigger asChild>
                  <Button variant="ghost" size="sm" className="max-w-56 min-w-0 shrink">
                    {user && (
                      <Avatar displayName={user.displayName} avatarUrl={user.avatarUrl} size={32} />
                    )}
                    <span className="truncate text-sm text-primary">{user?.displayName}</span>
                  </Button>
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end">
                  <DropdownMenuItem asChild>
                    <Link to="/profile" className="wrap-anywhere">
                      {user?.displayName}
                    </Link>
                  </DropdownMenuItem>
                  <DropdownMenuItem onSelect={logOut}>{t('nav.logout')}</DropdownMenuItem>
                </DropdownMenuContent>
              </DropdownMenu>
            </>
          ) : (
            <>
              <Button asChild variant="ghost" size="sm">
                <Link to="/login">{t('nav.login')}</Link>
              </Button>
              <LanguageSwitcher />
              <Button asChild>
                <Link to="/register">{t('nav.register')}</Link>
              </Button>
            </>
          )}
        </div>

        {/* Mobile menu */}
        <Sheet open={menuOpen} onOpenChange={setMenuOpen}>
          <SheetTrigger asChild>
            <Button variant="ghost" size="icon" className={from.menu} aria-label="Toggle menu">
              <Menu className="size-5" />
            </Button>
          </SheetTrigger>
          {/* `data-site-menu`: the chat, which lies above the menu, hides an open conversation while it is open (#277). */}
          <SheetContent side="right" className="w-72" onCloseAutoFocus={keepFocusElsewhere} data-site-menu="">
            <SheetHeader>
              <SheetTitle className="sr-only">{t('nav.brand')}</SheetTitle>
            </SheetHeader>
            {/* Scrolls on a phone held sideways, under the X, and clear of the chat's round button at its end (#273). */}
            <div className="flex min-h-0 flex-1 flex-col gap-1 overflow-y-auto px-4 pb-20">
              <SheetClose asChild>
                <Button asChild variant="ghost" className="justify-start">
                  <Link to="/">{t('nav.home')}</Link>
                </Button>
              </SheetClose>
              <SheetClose asChild>
                <Button asChild variant="ghost" className="justify-start">
                  <Link to="/browse">{t('nav.browse')}</Link>
                </Button>
              </SheetClose>
              <SheetClose asChild>
                <Button asChild variant="ghost" className="justify-start">
                  <Link to="/catalog">{t('nav.catalog')}</Link>
                </Button>
              </SheetClose>
              <SheetClose asChild>
                <Button asChild variant="ghost" className="justify-start">
                  <Link to="/marketplace">{t('nav.marketplace')}</Link>
                </Button>
              </SheetClose>
              <SheetClose asChild>
                <Button asChild variant="ghost" className="justify-start">
                  <Link to="/auctions">{t('nav.auctions')}</Link>
                </Button>
              </SheetClose>
              {isAuthenticated && (
                <SheetClose asChild>
                  <Button asChild variant="ghost" className="justify-start">
                    <Link to="/dashboard">{t('nav.myBar')}</Link>
                  </Button>
                </SheetClose>
              )}
              {isAuthenticated && (
                <SheetClose asChild>
                  <Button asChild variant="ghost" className="justify-start">
                    <Link to="/offers">{t('nav.offers')}</Link>
                  </Button>
                </SheetClose>
              )}
              {isAuthenticated && (
                <SheetClose asChild>
                  <Button variant="ghost" className="justify-start" onClick={openInbox}>
                    {t('nav.messages')}
                  </Button>
                </SheetClose>
              )}
              {user?.isAdmin && (
                <SheetClose asChild>
                  <Button asChild variant="ghost" className="justify-start">
                    <Link to="/admin/product-requests">{t('nav.productRequests')}</Link>
                  </Button>
                </SheetClose>
              )}
              {user?.isAdmin && (
                <SheetClose asChild>
                  <Button asChild variant="ghost" className="justify-start">
                    <Link to="/admin/barcodes">{t('nav.productBarcodes')}</Link>
                  </Button>
                </SheetClose>
              )}

              <Separator className="my-3" />

              {isAuthenticated ? (
                <div className="flex flex-col gap-3">
                  <SheetClose asChild>
                    <Link to="/profile" className="flex items-center gap-3">
                      {user && (
                        <Avatar
                          displayName={user.displayName}
                          avatarUrl={user.avatarUrl}
                          size={32}
                        />
                      )}
                      <span className="min-w-0 text-sm wrap-anywhere text-primary">{user?.displayName}</span>
                    </Link>
                  </SheetClose>
                  <div className="flex items-center gap-2">
                    <NotificationBell onOpenItem={() => setMenuOpen(false)} />
                    <LanguageSwitcher />
                  </div>
                  <SheetClose asChild>
                    <Button
                      variant="outline"
                      className="justify-start"
                      onClick={logOut}
                    >
                      {t('nav.logout')}
                    </Button>
                  </SheetClose>
                </div>
              ) : (
                <div className="flex flex-col gap-3">
                  <SheetClose asChild>
                    <Button asChild variant="ghost" className="justify-start">
                      <Link to="/login">{t('nav.login')}</Link>
                    </Button>
                  </SheetClose>
                  <SheetClose asChild>
                    <Button asChild className="justify-start">
                      <Link to="/register">{t('nav.register')}</Link>
                    </Button>
                  </SheetClose>
                  <LanguageSwitcher />
                </div>
              )}
            </div>
          </SheetContent>
        </Sheet>
      </nav>
    </div>
  )
}
