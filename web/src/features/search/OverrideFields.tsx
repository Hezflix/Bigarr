import { useQuery } from '@tanstack/react-query'
import { CheckIcon, ChevronsUpDownIcon, XIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { quality } from '@/api/client'
import { QualitySelect } from '@/components/QualitySelect'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Command, CommandEmpty, CommandInput, CommandItem, CommandList } from '@/components/ui/command'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'

/** The placeholders and the clear button's text, when the fields describe a file on disk rather than a release title. */
export type OverrideTexts = { qualityPlaceholder: string; languagesPlaceholder: string; clearLanguages: string }

/**
 * The quality and the languages of a release as the user says they are, each started from the parse. The parse is shown
 * beside the label, so what changed is plain. Without a parse (a file's edit), no hint is shown and <c>texts</c> words it.
 */
export function OverrideFields({
  parsedQuality,
  parsedLanguages,
  qualityId,
  languages,
  onQuality,
  onLanguages,
  parsedReleaseGroup,
  releaseGroup,
  onReleaseGroup,
  idPrefix,
  texts,
}: {
  parsedQuality?: string
  parsedLanguages?: string[]
  qualityId: number
  languages: string[]
  onQuality: (id: number) => void
  onLanguages: (names: string[]) => void
  /** The release group, shown only when <c>onReleaseGroup</c> is given (a grab's override; the file edit has its own). */
  parsedReleaseGroup?: string
  releaseGroup?: string
  onReleaseGroup?: (group: string) => void
  idPrefix: string
  texts?: OverrideTexts
}) {
  const { t } = useTranslation()
  const words: OverrideTexts = texts ?? {
    qualityPlaceholder: t('grabOverride.qualityPlaceholder'),
    languagesPlaceholder: t('grabOverride.languagesPlaceholder'),
    clearLanguages: t('grabOverride.clearLanguages'),
  }
  const languageList = useQuery({ queryKey: ['languages'], queryFn: quality.languages, staleTime: Number.POSITIVE_INFINITY })
  const toggle = (name: string) => onLanguages(languages.includes(name) ? languages.filter((l) => l !== name) : [...languages, name])

  // From two columns on, each field is a subgrid of the same rows: a label whose hint wraps keeps both controls level.
  const field = 'grid content-start gap-2 sm:row-span-3 sm:grid-rows-subgrid'
  return (
    <div className="grid gap-4 sm:grid-cols-2 sm:gap-y-2">
      <div className={field}>
        <Label htmlFor={`${idPrefix}-quality`} className="flex-wrap gap-y-1 self-end">
          {t('grabOverride.quality')}
          {parsedQuality !== undefined && <span className="font-normal text-muted-foreground">{t('grabOverride.parsed', { value: parsedQuality })}</span>}
        </Label>
        <QualitySelect
          id={`${idPrefix}-quality`}
          value={qualityId}
          onChange={onQuality}
          placeholder={words.qualityPlaceholder}
          className="w-full"
          contentClassName="max-h-72"
          testId={`${idPrefix}-quality`}
        />
      </div>
      <div className={field}>
        <Label htmlFor={`${idPrefix}-languages`} className="flex-wrap gap-y-1 self-end">
          {t('grabOverride.languages')}
          {parsedLanguages !== undefined && (
            <span className="font-normal text-muted-foreground">{t('grabOverride.parsed', { value: parsedLanguages.length > 0 ? parsedLanguages.join(', ') : t('grabOverride.none') })}</span>
          )}
        </Label>
        <Popover>
          <PopoverTrigger asChild>
            <Button id={`${idPrefix}-languages`} type="button" variant="outline" className="h-auto min-h-9 w-full justify-between font-normal" data-testid={`${idPrefix}-languages`}>
              <span className="flex min-w-0 flex-wrap gap-1">
                {languages.length === 0 ? (
                  <span className="text-muted-foreground">{words.languagesPlaceholder}</span>
                ) : (
                  languages.map((l) => (
                    <Badge key={l} variant="secondary">
                      {l}
                    </Badge>
                  ))
                )}
              </span>
              <ChevronsUpDownIcon className="opacity-50" />
            </Button>
          </PopoverTrigger>
          <PopoverContent className="w-64 p-0" align="start">
            <Command>
              <CommandInput placeholder={t('grabOverride.findLanguage')} />
              <CommandList className="max-h-64">
                <CommandEmpty>{t('grabOverride.noLanguage')}</CommandEmpty>
                {(languageList.data ?? []).map((l) => (
                  <CommandItem key={l.id} value={l.name} onSelect={() => toggle(l.name)} data-testid={`${idPrefix}-language`}>
                    <CheckIcon className={languages.includes(l.name) ? 'opacity-100' : 'opacity-0'} />
                    {l.name}
                  </CommandItem>
                ))}
              </CommandList>
            </Command>
          </PopoverContent>
        </Popover>
        {languages.length > 0 && (
          <Button type="button" variant="link" size="sm" className="h-auto justify-start p-0 text-xs" onClick={() => onLanguages([])}>
            <XIcon />
            {words.clearLanguages}
          </Button>
        )}
      </div>
      {onReleaseGroup && (
        <div className={`${field} sm:mt-2`}>
          <Label htmlFor={`${idPrefix}-release-group`} className="flex-wrap gap-y-1 self-end">
            {t('grabOverride.releaseGroup')}
            {parsedReleaseGroup !== undefined && (
              <span className="font-normal text-muted-foreground">{t('grabOverride.parsed', { value: parsedReleaseGroup || t('grabOverride.none') })}</span>
            )}
          </Label>
          <Input
            id={`${idPrefix}-release-group`}
            value={releaseGroup ?? ''}
            onChange={(e) => onReleaseGroup(e.target.value)}
            placeholder={t('grabOverride.releaseGroupPlaceholder')}
            data-testid={`${idPrefix}-release-group`}
          />
        </div>
      )}
    </div>
  )
}
