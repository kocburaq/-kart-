import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, ChevronRight, FileText, Info, Paperclip } from 'lucide-react'
import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { FormRenderer, applyFieldUpdate } from '@/components/form/FormRenderer'
import { Alert, Badge, Button, Card, Modal, PageHeader, Spinner, cx } from '@/components/ui'
import { api, ApiError, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDateTime } from '@/lib/format'
import type { FormData } from '@/lib/forms'
import { VERSION_STATUS_LABELS, type TemplateSummary, type TemplateVersion, type TemplateVersionRef, type TemplateVersionStatus } from '@/lib/types'

const versionTone = (s: TemplateVersionStatus) => (s === 'Published' ? 'ok' : s === 'Draft' ? 'warn' : 'neutral')

/** Ana ve ek formlar aynı katalogda; her şablon açılınca bölümleri görünür. */
export function TemplatesPage() {
  const catalog = useQuery({ queryKey: ['templates'], queryFn: () => api.get<TemplateSummary[]>('/api/templates') })
  const [open, setOpen] = useState<Set<string>>(new Set())
  const toggle = (id: string) =>
    setOpen((s) => {
      const n = new Set(s)
      if (n.has(id)) n.delete(id)
      else n.add(id)
      return n
    })

  return (
    <>
      <PageHeader
        title="Form şablonları"
        description="İş kartlarında kullanılan ana ve ek izin formları. Yayınlanmış sürüm değiştirilemez; değişiklik yeni sürümle yapılır ve mevcut kartlar kendi sürümlerinde kalır."
      />
      {catalog.isPending ? (
        <Spinner />
      ) : catalog.error ? (
        <Alert>{errorMessage(catalog.error)}</Alert>
      ) : (
        <Card>
          <ul className="divide-y divide-border">
            {catalog.data.map((t) => {
              const isOpen = open.has(t.id)
              const current = t.published ?? t.draft
              return (
                <li key={t.id} className={cx(t.kind === 'Supplement' && 'sm:pl-6')}>
                  <div className="flex flex-wrap items-center gap-3 px-4 py-3">
                    <button type="button" onClick={() => toggle(t.id)} className="rounded p-1 text-muted hover:bg-surface-2" aria-expanded={isOpen} aria-label={isOpen ? 'Daralt' : 'Bölümleri göster'}>
                      {isOpen ? <ChevronDown className="size-4" /> : <ChevronRight className="size-4" />}
                    </button>
                    <Badge tone={t.kind === 'Main' ? 'accent' : 'neutral'}>{t.shortCode}</Badge>
                    <div className="min-w-0 flex-1">
                      <p className="font-medium">{t.name}</p>
                      <p className="text-xs text-muted">
                        {t.kind === 'Main' ? 'Ana form — her kartta zorunlu' : t.attachedBy.length ? `Ana formda “${t.attachedBy.join('”, “')}” seçilince bağlanır` : 'Ek form'}
                      </p>
                    </div>
                    <div className="flex flex-wrap items-center gap-1.5">
                      {t.published && <Badge tone="ok">v{t.published.version} yayında</Badge>}
                      {t.draft && <Badge tone="warn">v{t.draft.version} taslak</Badge>}
                    </div>
                    {current && (
                      <Link to={`/sablonlar/surum/${current.id}`} className="text-sm text-accent hover:underline">
                        Görüntüle
                      </Link>
                    )}
                  </div>
                  {isOpen && (
                    <div className="border-t border-border bg-surface-2/40 px-4 py-3 sm:pl-16">
                      <ol className="space-y-1 text-sm">
                        {t.outline.map((s) => (
                          <li key={s.sectionId} className="flex items-center gap-2">
                            <FileText className="size-3.5 text-muted" />
                            <span className="flex-1">{s.title}</span>
                            <span className="text-xs text-muted">{s.fieldCount} alan</span>
                          </li>
                        ))}
                      </ol>
                      {t.sourceNote && (
                        <p className="mt-3 flex gap-1.5 text-xs text-muted">
                          <Info className="mt-0.5 size-3.5 shrink-0" />
                          {t.sourceNote}
                        </p>
                      )}
                    </div>
                  )}
                </li>
              )
            })}
          </ul>
        </Card>
      )}
    </>
  )
}

/** /sablonlar/surum/:id — sürümün canlı önizlemesi; admin için taslak düzenleme ve yayınlama. */
export function TemplateVersionPage() {
  const { id } = useParams()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const { hasRole } = useAuth()
  const isAdmin = hasRole('Admin')

  const version = useQuery({ queryKey: ['template-version', id], queryFn: () => api.get<TemplateVersion>(`/api/template-versions/${id}`) })
  const versions = useQuery({
    queryKey: ['template-versions', version.data?.templateId],
    queryFn: () => api.get<TemplateVersionRef[]>(`/api/templates/${version.data!.templateId}/versions`),
    enabled: !!version.data,
  })

  const [trial, setTrial] = useState<FormData>({})
  const [json, setJson] = useState('')
  const [note, setNote] = useState('')
  const [schemaErrors, setSchemaErrors] = useState<string[]>([])
  const [confirmPublish, setConfirmPublish] = useState(false)

  useEffect(() => {
    if (version.data) {
      setJson(JSON.stringify(version.data.schema, null, 2))
      setNote(version.data.changeNote ?? '')
      setTrial({})
    }
  }, [version.data])

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['templates'] })
    qc.invalidateQueries({ queryKey: ['template-versions'] })
  }
  const onSchemaError = (e: unknown) => setSchemaErrors(e instanceof ApiError && Array.isArray(e.details) ? (e.details as string[]) : [errorMessage(e)])

  const newDraft = useMutation({
    mutationFn: () => api.post<TemplateVersion>(`/api/templates/${version.data!.templateId}/draft`),
    onSuccess: (v) => {
      refresh()
      navigate(`/sablonlar/surum/${v.id}`)
    },
  })
  const save = useMutation({
    mutationFn: () => {
      let schema: unknown
      try {
        schema = JSON.parse(json)
      } catch (e) {
        throw new Error(`JSON okunamadı: ${(e as Error).message}`)
      }
      return api.put<TemplateVersion>(`/api/template-versions/${id}`, { schema, changeNote: note })
    },
    onSuccess: (v) => {
      setSchemaErrors([])
      qc.setQueryData(['template-version', id], v)
      refresh()
    },
    onError: onSchemaError,
  })
  const publish = useMutation({
    mutationFn: () => api.post<TemplateVersion>(`/api/template-versions/${id}/publish`),
    onSuccess: (v) => {
      setConfirmPublish(false)
      qc.setQueryData(['template-version', id], v)
      refresh()
    },
    onError: (e) => {
      setConfirmPublish(false)
      onSchemaError(e)
    },
  })
  const discard = useMutation({
    mutationFn: () => api.del(`/api/template-versions/${id}`),
    onSuccess: () => {
      refresh()
      navigate('/sablonlar')
    },
  })

  if (version.isPending) return <Spinner />
  if (version.error) return <Alert>{errorMessage(version.error)}</Alert>
  const v = version.data
  const isDraft = v.status === 'Draft'
  const hasDraft = versions.data?.some((x) => x.status === 'Draft')

  return (
    <>
      <Link to="/sablonlar" className="text-sm text-muted hover:text-text">
        ← Form şablonları
      </Link>
      <PageHeader
        title={`${v.name} — v${v.version}`}
        description={
          <span className="inline-flex flex-wrap items-center gap-2">
            <Badge tone={versionTone(v.status)}>{VERSION_STATUS_LABELS[v.status]}</Badge>
            {v.publishedAt ? `Yayın: ${fmtDateTime(v.publishedAt)}` : `Oluşturma: ${fmtDateTime(v.createdAt)}`}
            {v.changeNote && <span>· {v.changeNote}</span>}
          </span>
        }
        actions={
          isAdmin &&
          (isDraft ? (
            <>
              <Button variant="ghost" className="text-danger" loading={discard.isPending} onClick={() => discard.mutate()}>
                Taslağı sil
              </Button>
              <Button onClick={() => setConfirmPublish(true)}>Yayınla</Button>
            </>
          ) : (
            !hasDraft && (
              <Button variant="secondary" loading={newDraft.isPending} onClick={() => newDraft.mutate()}>
                Yeni sürüm taslağı oluştur
              </Button>
            )
          ))
        }
      />

      {newDraft.error && <Alert>{errorMessage(newDraft.error)}</Alert>}

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <div className="min-w-0">
          <div className="mb-3 flex flex-wrap items-baseline justify-between gap-2">
            <h2 className="font-semibold">Form önizlemesi</h2>
            <span className="text-xs text-muted">Burada doldurulanlar kaydedilmez; formun nasıl göründüğünü denemek içindir.</span>
          </div>
          <FormRenderer schema={v.schema} data={trial} onChange={(id, update) => setTrial((d) => applyFieldUpdate(d, id, update))} sectionAnchorPrefix="tpl" />
        </div>

        <aside className="space-y-4">
          <Card className="p-4">
            <h3 className="text-sm font-semibold">Sürümler</h3>
            <ul className="mt-2 space-y-1 text-sm">
              {versions.data?.map((x) => (
                <li key={x.id}>
                  <Link to={`/sablonlar/surum/${x.id}`} className={cx('flex items-center justify-between rounded-md px-2 py-1.5 hover:bg-surface-2', x.id === v.id && 'bg-accent-soft')}>
                    <span>v{x.version}</span>
                    <Badge tone={versionTone(x.status)}>{VERSION_STATUS_LABELS[x.status]}</Badge>
                  </Link>
                </li>
              ))}
            </ul>
          </Card>

          {isAdmin && isDraft && (
            <Card className="p-4">
              <h3 className="text-sm font-semibold">Şema (JSON)</h3>
              <p className="mt-1 text-xs text-muted">
                Taslak sürüm düzenlenebilir. Kaydederken sunucu şemayı denetler. Ek form bağlantıları için seçeneklerdeki <code>attach</code> alanına şablon kodunu yazın.
              </p>
              {schemaErrors.length > 0 && (
                <div className="mt-3">
                  <Alert>
                    <ul className="list-inside list-disc">
                      {schemaErrors.map((e) => (
                        <li key={e}>{e}</li>
                      ))}
                    </ul>
                  </Alert>
                </div>
              )}
              <textarea
                className="mt-3 h-96 w-full rounded-lg border border-border bg-surface-2 p-2 font-mono text-xs focus:border-accent focus:outline-none"
                spellCheck={false}
                value={json}
                onChange={(e) => setJson(e.target.value)}
                aria-label="Şema JSON"
              />
              <input
                className="mt-2 h-9 w-full rounded-lg border border-border bg-surface px-3 text-sm focus:border-accent focus:outline-none"
                placeholder="Değişiklik notu"
                value={note}
                maxLength={1000}
                onChange={(e) => setNote(e.target.value)}
              />
              <Button className="mt-2 w-full" variant="secondary" loading={save.isPending} onClick={() => save.mutate()}>
                Taslağı kaydet
              </Button>
            </Card>
          )}

          {!isDraft && (
            <p className="flex gap-1.5 text-xs text-muted">
              <Paperclip className="mt-0.5 size-3.5 shrink-0" />
              Yayınlanmış ve eski sürümler değiştirilemez. Bu sürümü kullanan kartlar her zaman bu hâliyle okunur.
            </p>
          )}
        </aside>
      </div>

      <Modal
        open={confirmPublish}
        onClose={() => setConfirmPublish(false)}
        title={`v${v.version} sürümünü yayınla`}
        footer={
          <>
            <Button variant="secondary" onClick={() => setConfirmPublish(false)}>
              Vazgeç
            </Button>
            <Button loading={publish.isPending} onClick={() => publish.mutate()}>
              Yayınla
            </Button>
          </>
        }
      >
        <p className="text-sm">
          Yayınlanan sürüm bundan sonra açılan kartlarda kullanılır ve artık değiştirilemez. Önceki yayındaki sürüm “eski sürüm” olur; onu kullanan kartlar etkilenmez. Kaydedilmemiş JSON
          değişiklikleri yayınlanmaz.
        </p>
      </Modal>
    </>
  )
}
