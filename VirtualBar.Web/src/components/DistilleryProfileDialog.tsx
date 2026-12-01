import { useRef, useState } from 'react'
import type { ChangeEvent, FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { ArrowLeft, ArrowRight, Loader2, Star, Trash2, Upload } from 'lucide-react'
import {
  deleteDistilleryPhoto,
  getDistilleryProfile,
  reorderDistilleryPhotos,
  updateDistilleryProfile,
  uploadDistilleryPhoto,
} from '../api/distilleriesApi'
import type { DistilleryDetail, DistilleryPhoto, DistilleryProfile, DistilleryTranslation } from '../types'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'

/** The bounds the API enforces (#142); checked here first so the admin gets a message in their language. */
const MIN_FOUNDED_YEAR = 1500
const MAX_PHOTOS = 20

type Language = DistilleryTranslation['languageCode']

/** The query keys the page reads, so every change here refreshes it. */
const detailKey = (id: string) => ['distilleries', 'detail', id]
const profileKey = (id: string) => ['distilleries', 'profile', id]

/** The first problem with the profile as typed, as an i18n key with its values, or null when it can be saved. */
function profileProblem(about: Record<Language, string>, founded: string, website: string) {
  if (about.en.trim() && !about.bg.trim()) return { key: 'distillery.bgRequired' }

  const maxYear = new Date().getFullYear()
  if (founded.trim()) {
    const year = Number(founded)
    if (!Number.isInteger(year) || year < MIN_FOUNDED_YEAR || year > maxYear)
      return { key: 'distillery.foundedInvalid', values: { min: MIN_FOUNDED_YEAR, max: maxYear } }
  }

  if (website.trim() && !isHttpsUrl(website.trim())) return { key: 'distillery.websiteInvalid' }

  return null
}

/** An absolute `https://` address with a host, as the API requires: it is rendered as a link. */
function isHttpsUrl(value: string) {
  try {
    const url = new URL(value)
    return url.protocol === 'https:' && url.hostname.length > 0
  } catch {
    return false
  }
}

/** The description, the founding year and the website, filled from the stored profile. */
function ProfileForm({ distilleryId, profile }: { distilleryId: string; profile: DistilleryProfile }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const textOf = (languageCode: Language) => profile.translations.find(tr => tr.languageCode === languageCode)?.about ?? ''

  const [about, setAbout] = useState<Record<Language, string>>({ bg: textOf('bg'), en: textOf('en') })
  const [founded, setFounded] = useState(profile.foundedYear?.toString() ?? '')
  const [website, setWebsite] = useState(profile.websiteUrl ?? '')
  const [problem, setProblem] = useState<ReturnType<typeof profileProblem>>(null)

  const saveMutation = useMutation({
    mutationFn: (next: DistilleryProfile) => updateDistilleryProfile(distilleryId, next),
    onSuccess: saved => {
      queryClient.setQueryData(profileKey(distilleryId), saved)
      queryClient.invalidateQueries({ queryKey: detailKey(distilleryId) })
      toast.success(t('distillery.profileSaved'))
    },
  })

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    const found = profileProblem(about, founded, website)
    setProblem(found)
    if (found) return

    saveMutation.mutate({
      foundedYear: founded.trim() ? Number(founded) : null,
      websiteUrl: website.trim() || null,
      // A blank language is left out, so the API removes it.
      translations: (['bg', 'en'] as const)
        .filter(languageCode => about[languageCode].trim())
        .map(languageCode => ({ languageCode, about: about[languageCode].trim() })),
    })
  }

  return (
    // noValidate: the checks below give the message in the page's language, not the browser's.
    <form onSubmit={onSubmit} noValidate className="space-y-4">
      <Tabs defaultValue="bg">
        <TabsList className="w-full">
          <TabsTrigger value="bg" className="flex-1">
            {t('lang.bg')}
          </TabsTrigger>
          <TabsTrigger value="en" className="flex-1">
            {t('lang.en')}
          </TabsTrigger>
        </TabsList>
        {(['bg', 'en'] as const).map(languageCode => (
          <TabsContent key={languageCode} value={languageCode} className="space-y-2 pt-3">
            <Label htmlFor={`about-${languageCode}`}>
              {t('distillery.aboutLabel')} ({t(`lang.${languageCode}`)})
            </Label>
            <Textarea
              id={`about-${languageCode}`}
              rows={8}
              value={about[languageCode]}
              onChange={e => setAbout(current => ({ ...current, [languageCode]: e.target.value }))}
              placeholder={t('distillery.aboutPlaceholder')}
            />
          </TabsContent>
        ))}
      </Tabs>

      <div className="grid gap-4 sm:grid-cols-[160px_1fr]">
        <div className="space-y-2">
          <Label htmlFor="distillery-founded">{t('distillery.foundedLabel')}</Label>
          <Input
            id="distillery-founded"
            inputMode="numeric"
            value={founded}
            onChange={e => setFounded(e.target.value)}
            placeholder="1815"
          />
        </div>
        <div className="space-y-2">
          <Label htmlFor="distillery-website">{t('distillery.websiteLabel')}</Label>
          <Input
            id="distillery-website"
            type="url"
            value={website}
            onChange={e => setWebsite(e.target.value)}
            placeholder="https://"
          />
        </div>
      </div>

      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {t(problem.key, problem.values ?? {})}
        </p>
      )}
      {saveMutation.isError && (
        <p role="alert" className="text-sm text-destructive">
          {t('distillery.profileError')}
        </p>
      )}

      <Button type="submit" disabled={saveMutation.isPending}>
        {saveMutation.isPending ? t('distillery.savingProfile') : t('distillery.saveProfile')}
      </Button>
    </form>
  )
}

/** The photos: upload, delete, reorder and pick the header. The page's own query holds them. */
function PhotosManager({ distillery }: { distillery: DistilleryDetail }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const inputRef = useRef<HTMLInputElement>(null)
  const [uploading, setUploading] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState<DistilleryPhoto | null>(null)
  // Shown in the dialog itself: a toast would sit behind its overlay.
  const [error, setError] = useState<string | null>(null)
  const photos = distillery.photos

  const refresh = () => queryClient.invalidateQueries({ queryKey: detailKey(distillery.id) })

  const reorderMutation = useMutation({
    mutationFn: (photoIds: string[]) => reorderDistilleryPhotos(distillery.id, photoIds),
    onMutate: () => setError(null),
    onSuccess: refresh,
    onError: () => setError(t('distillery.photoError')),
  })

  const deleteMutation = useMutation({
    mutationFn: (photoId: string) => deleteDistilleryPhoto(distillery.id, photoId),
    onMutate: () => setError(null),
    onSuccess: () => {
      setConfirmDelete(null)
      return refresh()
    },
    onError: () => {
      setConfirmDelete(null)
      setError(t('distillery.photoError'))
    },
  })

  async function handleUpload(event: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(event.target.files ?? []).slice(0, MAX_PHOTOS - photos.length)
    if (files.length === 0) return
    setError(null)
    setUploading(true)
    // One at a time, so the gallery keeps the order they were picked in.
    for (const file of files) {
      try {
        await uploadDistilleryPhoto(distillery.id, file)
      } catch {
        setError(t('distillery.uploadError'))
      }
    }
    setUploading(false)
    event.target.value = ''
    await refresh()
  }

  /** The photo ids with the photo at `from` moved to `to`. */
  const moved = (from: number, to: number) => {
    const ids = photos.map(p => p.id)
    const [id] = ids.splice(from, 1)
    ids.splice(to, 0, id)
    return ids
  }

  const busy = uploading || reorderMutation.isPending || deleteMutation.isPending

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <div className="text-sm font-medium">{t('distillery.photosLabel')}</div>
          <p className="text-xs text-muted-foreground">{t('distillery.photosHint', { max: MAX_PHOTOS })}</p>
        </div>
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={busy || photos.length >= MAX_PHOTOS}
          onClick={() => inputRef.current?.click()}
        >
          {uploading ? <Loader2 className="size-3.5 animate-spin" /> : <Upload className="size-3.5" />}
          {uploading ? t('distillery.uploadingPhotos') : t('distillery.uploadPhotos')}
        </Button>
        <input
          ref={inputRef}
          type="file"
          multiple
          accept="image/jpeg,image/png,image/webp"
          className="hidden"
          data-testid="distillery-photo-input"
          onChange={handleUpload}
        />
      </div>

      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}

      {photos.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('distillery.noPhotos')}</p>
      ) : (
        <ul className="grid grid-cols-[repeat(auto-fill,minmax(150px,1fr))] gap-3">
          {photos.map((photo, index) => (
            <li key={photo.id} className="overflow-hidden rounded-md border border-border">
              <div className="relative h-24">
                <img
                  src={photo.url}
                  alt={t('distillery.photoAlt', { name: distillery.name, number: index + 1 })}
                  className="size-full object-cover"
                />
                {photo.isPrimary && (
                  <Badge className="absolute left-1.5 top-1.5">{t('distillery.headerPhoto')}</Badge>
                )}
              </div>
              <div className="flex items-center justify-between gap-1 p-1.5">
                <div className="flex gap-1">
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon-xs"
                    disabled={busy || index === 0}
                    onClick={() => reorderMutation.mutate(moved(index, index - 1))}
                    aria-label={t('distillery.moveEarlier')}
                    title={t('distillery.moveEarlier')}
                  >
                    <ArrowLeft className="size-3.5" />
                  </Button>
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon-xs"
                    disabled={busy || index === photos.length - 1}
                    onClick={() => reorderMutation.mutate(moved(index, index + 1))}
                    aria-label={t('distillery.moveLater')}
                    title={t('distillery.moveLater')}
                  >
                    <ArrowRight className="size-3.5" />
                  </Button>
                  {!photo.isPrimary && (
                    <Button
                      type="button"
                      variant="ghost"
                      size="icon-xs"
                      disabled={busy}
                      onClick={() => reorderMutation.mutate(moved(index, 0))}
                      aria-label={t('distillery.makeHeader')}
                      title={t('distillery.makeHeader')}
                    >
                      <Star className="size-3.5" />
                    </Button>
                  )}
                </div>
                <Button
                  type="button"
                  variant="ghost"
                  size="icon-xs"
                  disabled={busy}
                  onClick={() => setConfirmDelete(photo)}
                  aria-label={t('distillery.deletePhoto')}
                  title={t('distillery.deletePhoto')}
                  className="text-destructive hover:bg-destructive/10"
                >
                  <Trash2 className="size-3.5" />
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}

      <AlertDialog open={confirmDelete !== null} onOpenChange={o => !o && setConfirmDelete(null)}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>{t('distillery.deletePhoto')}</AlertDialogTitle>
            <AlertDialogDescription>{t('distillery.deletePhotoConfirm')}</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={deleteMutation.isPending}>{t('distillery.cancel')}</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              disabled={deleteMutation.isPending}
              onClick={e => {
                e.preventDefault()
                if (confirmDelete) deleteMutation.mutate(confirmDelete.id)
              }}
            >
              {t('distillery.deletePhotoConfirmBtn')}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  )
}

/**
 * The admin's editor of a distillery's profile (#142): the description in bg and en, the founding year, the website and
 * the photos. Rendered only for an admin; the API refuses everyone else anyway.
 */
export default function DistilleryProfileDialog({
  distillery,
  open,
  onOpenChange,
}: {
  distillery: DistilleryDetail
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const { t } = useTranslation()

  const profileQuery = useQuery({
    queryKey: profileKey(distillery.id),
    queryFn: () => getDistilleryProfile(distillery.id),
    enabled: open,
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90vh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{t('distillery.profileTitle', { name: distillery.name })}</DialogTitle>
          <DialogDescription>{t('distillery.profileDescription')}</DialogDescription>
        </DialogHeader>

        {profileQuery.isPending && <Skeleton className="h-64 w-full" />}
        {profileQuery.isError && <p className="text-sm text-destructive">{t('distillery.error')}</p>}
        {/* Keyed by the loaded profile, so the form starts from what is stored. */}
        {profileQuery.data && <ProfileForm key={distillery.id} distilleryId={distillery.id} profile={profileQuery.data} />}

        <div className="border-t border-border pt-4">
          <PhotosManager distillery={distillery} />
        </div>
      </DialogContent>
    </Dialog>
  )
}
