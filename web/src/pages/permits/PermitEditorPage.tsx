import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, Check, ChevronDown, ChevronRight, CircleAlert, CloudOff, Eye, Loader2, ListTree, Users } from 'lucide-react'
import { useEffect, useMemo, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { FormRenderer } from '@/components/form/FormRenderer'
import { Alert, Badge, Button, Card, Field, Input, Modal, Spinner, cx } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { fmtDate } from '@/lib/format'
import { progress, type FormData } from '@/lib/forms'
import type { Candidate, PermitDetail } from '@/lib/types'
import { PermitDocumentPage } from './PermitDocument'
import { factoryToday } from './PermitsPage'
import { usePermitEditor, type HeaderBody, type SaveState } from './usePermitEditor'

/** /izinler/:id — düzenlenebilir taslaksa düzenleyici, değilse belge görünümü. */
export function PermitPage() {
  const { id } = useParams()
  const permit = useQuery({
    queryKey: ['permit', id],
    queryFn: () => api.get<PermitDetail>(`/api/permits/${id}`),
    // Canlı kartlarda durum (aktifleşme, süre dolması, başkalarının onayları) yarım dakikada bir tazelenir.
    refetchInterval: (q) => (q.state.data && !['Draft', 'Cancelled', 'Rejected', 'Closed'].includes(q.state.data.status) ? 30_000 : false),
  })

  if (permit.isPending) return <Spinner />
  if (permit.error) return <Alert>{errorMessage(permit.error)}</Alert>
  if (!permit.data.canEdit) return <PermitDocumentPage permit={permit.data} />
  return <PermitEditor key={permit.data.id} initial={permit.data} />
}

const HEADER_NODE = 'kart'

function PermitEditor({ initial }: { initial: PermitDetail }) {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const { detail, drafts, state, error, setError, changeForm, flush, updateHeader, cancel } = usePermitEditor(initial)
  const [selected, setSelected] = useState<string>(params.get('form') ?? HEADER_NODE)
  const [treeOpen, setTreeOpen] = useState(false)
  const [confirmCancel, setConfirmCancel] = useState(false)
  const [busy, setBusy] = useState(false)
  // Önizlemeden "düzelt" bağlantısıyla gelindiyse ilgili bölüme kaydırılır.
  const [scrollTarget, setScrollTarget] = useState<string | null>(() =>
    params.get('form') && params.get('section') ? `${params.get('form')}-${params.get('section')}` : null,
  )

  const form = detail.forms.find((f) => f.id === selected)
  // Seçili ek form, ana formdaki seçim kaldırıldığı için karttan çıktıysa kart bilgilerine dön.
  useEffect(() => {
    if (selected !== HEADER_NODE && !form) setSelected(HEADER_NODE)
  }, [selected, form])

  // Kaydırma, seçilen form çizildikten sonra yapılır (başka düğümden geçişte bölüm henüz DOM'da olmayabilir).
  useEffect(() => {
    if (!scrollTarget) return
    const el = document.getElementById(scrollTarget)
    if (el) {
      el.scrollIntoView({ behavior: 'smooth', block: 'start' })
      setScrollTarget(null)
    }
  }, [scrollTarget, selected])

  const headerIssues = detail.issues.filter((i) => !i.formId)
  const totalIssues = detail.issues.length

  async function goPreview() {
    setBusy(true)
    const ok = await flush()
    setBusy(false)
    if (ok) navigate(`/izinler/${detail.id}/onizleme`)
  }

  function select(nodeId: string, sectionId?: string) {
    setSelected(nodeId)
    setTreeOpen(false)
    if (sectionId) setScrollTarget(`${nodeId}-${sectionId}`)
    else window.scrollTo({ top: 0 })
  }

  const tree = (
    <CardTree
      detail={detail}
      drafts={drafts}
      selected={selected}
      onSelect={select}
      footer={
        <Button className="w-full" onClick={goPreview} loading={busy}>
          <Eye className="size-4" /> Önizle ve gönder
        </Button>
      }
    />
  )

  return (
    <>
      <div className="mb-5 flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <Link to="/izinler" className="text-sm text-muted hover:text-text">
            ← İş izinleri
          </Link>
          <h1 className="mt-1 text-xl font-semibold tracking-tight sm:text-2xl">{detail.title}</h1>
          <p className="mt-1 text-sm text-muted">
            <span className="font-mono">{detail.serialNo}</span> · {detail.company.name} · {fmtDate(detail.workDate)} {detail.startTime}–{detail.endTime}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <SaveIndicator state={state} />
          <Button variant="ghost" className="text-danger" onClick={() => setConfirmCancel(true)}>
            Taslağı iptal et
          </Button>
          <Button onClick={goPreview} loading={busy} className="hidden sm:inline-flex">
            <Eye className="size-4" /> Önizle ve gönder
          </Button>
        </div>
      </div>

      {detail.workflow.returnReason && (
        <div className="mb-4">
          <Alert tone="warn">
            <strong>Mühendis düzeltme için iade etti:</strong> {detail.workflow.returnReason}
            <span className="mt-0.5 block text-xs">Düzeltip yeniden gönderdiğinizde önceki onaylar geçersiz sayılır ve onay akışı baştan başlar.</span>
          </Alert>
        </div>
      )}

      {error && (
        <div className="mb-4">
          <Alert tone="warn">
            {error}{' '}
            <button type="button" className="underline" onClick={() => setError(null)}>
              Kapat
            </button>
          </Alert>
        </div>
      )}

      {/* Mobil: kart ağacı açılır panel */}
      <div className="mb-4 lg:hidden">
        <Button variant="secondary" className="w-full justify-between" onClick={() => setTreeOpen((o) => !o)} aria-expanded={treeOpen}>
          <span className="flex items-center gap-2">
            <ListTree className="size-4" /> Kart içeriği
          </span>
          <span className="flex items-center gap-2">
            {totalIssues > 0 && <Badge tone="danger">{totalIssues} eksik</Badge>}
            <ChevronDown className={cx('size-4 transition', treeOpen && 'rotate-180')} />
          </span>
        </Button>
        {treeOpen && <div className="mt-2">{tree}</div>}
      </div>

      <div className="grid gap-6 lg:grid-cols-[300px_minmax(0,1fr)]">
        <aside className="hidden lg:sticky lg:top-6 lg:block lg:self-start">{tree}</aside>
        <div className="min-w-0">
          {selected === HEADER_NODE || !form ? (
            <HeaderPanel detail={detail} issues={headerIssues} onSave={updateHeader} saving={state === 'saving'} />
          ) : (
            <>
              <div className="mb-4 flex flex-wrap items-baseline justify-between gap-2">
                <div>
                  <h2 className="text-lg font-semibold">{form.schema.title}</h2>
                  <p className="text-sm text-muted">
                    {form.kind === 'Main' ? 'Ana form' : `Ek form${form.source ? ` — “${form.source}” seçimiyle bağlandı` : ''}`} · şablon v{form.version}
                    {form.schema.documentNo && <> · {form.schema.documentNo}</>}
                  </p>
                </div>
              </div>
              <FormRenderer
                schema={form.schema}
                data={drafts[form.id] ?? {}}
                onChange={(fieldId, update) => changeForm(form.id, fieldId, update)}
                issues={detail.issues.filter((i) => i.formId === form.id)}
                attachNames={detail.templateNames}
                sectionAnchorPrefix={form.id}
              />
              {form.kind === 'Main' && (
                <p className="mt-4 text-xs text-muted">
                  1.3 ve 1.4'te yaptığınız seçimler kaydedilince ilgili ek formlar soldaki kart ağacına eklenir veya çıkarılır. Çıkarılan ek formun verisi silinir.
                </p>
              )}
            </>
          )}
        </div>
      </div>

      <div className="sticky bottom-0 -mx-4 mt-6 border-t border-border bg-bg/95 px-4 py-3 backdrop-blur sm:hidden">
        <Button className="w-full" onClick={goPreview} loading={busy}>
          <Eye className="size-4" /> Önizle ve gönder
        </Button>
      </div>

      <Modal
        open={confirmCancel}
        onClose={() => setConfirmCancel(false)}
        title="Taslağı iptal et"
        footer={
          <>
            <Button variant="secondary" onClick={() => setConfirmCancel(false)}>
              Vazgeç
            </Button>
            <Button
              variant="danger"
              onClick={async () => {
                setConfirmCancel(false)
                await flush()
                await cancel().catch(() => undefined)
              }}
            >
              İptal et
            </Button>
          </>
        }
      >
        <p className="text-sm">
          <strong>{detail.serialNo}</strong> numaralı taslak iptal edilecek. İptal edilen kart düzenlenemez ve gönderilemez; kayıt geçmişte kalır.
        </p>
      </Modal>
    </>
  )
}

function SaveIndicator({ state }: { state: SaveState }) {
  const map = {
    saved: { icon: <Check className="size-4" />, text: 'Kaydedildi', cls: 'text-ok' },
    pending: { icon: <Loader2 className="size-4" />, text: 'Değişiklikler kaydedilecek', cls: 'text-muted' },
    saving: { icon: <Loader2 className="size-4 animate-spin" />, text: 'Kaydediliyor…', cls: 'text-muted' },
    error: { icon: <CloudOff className="size-4" />, text: 'Kaydedilemedi', cls: 'text-danger' },
  }[state]
  return (
    <span className={cx('inline-flex items-center gap-1.5 px-2 text-sm', map.cls)} role="status" aria-live="polite">
      {map.icon}
      {map.text}
    </span>
  )
}

/** Açılır/kapanır kart ağacı: kart bilgileri, ana form ve bağlı ek formlar, bölüm bölüm eksik sayısıyla. */
function CardTree({
  detail,
  drafts,
  selected,
  onSelect,
  footer,
}: {
  detail: PermitDetail
  drafts: Record<string, FormData>
  selected: string
  onSelect: (nodeId: string, sectionId?: string) => void
  footer: React.ReactNode
}) {
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const toggle = (id: string) =>
    setCollapsed((s) => {
      const n = new Set(s)
      if (n.has(id)) n.delete(id)
      else n.add(id)
      return n
    })
  const headerIssues = detail.issues.filter((i) => !i.formId).length

  return (
    <Card className="flex max-h-[calc(100vh-3rem)] flex-col overflow-hidden">
      <nav aria-label="Kart ağacı" className="min-h-0 flex-1 overflow-y-auto p-2">
        <button
          type="button"
          onClick={() => onSelect(HEADER_NODE)}
          className={cx('flex w-full items-center gap-2 rounded-lg px-2.5 py-2 text-left text-sm', selected === HEADER_NODE ? 'bg-accent-soft font-medium' : 'hover:bg-surface-2')}
        >
          <Users className="size-4 shrink-0 text-muted" />
          <span className="flex-1">Kart bilgileri ve ekip</span>
          <IssueDot count={headerIssues} />
        </button>

        <ul className="mt-1 space-y-0.5">
          {detail.forms.map((f) => {
            const open = !collapsed.has(f.id)
            const issues = detail.issues.filter((i) => i.formId === f.id)
            const prog = progress(f.schema, drafts[f.id] ?? {})
            return (
              <li key={f.id}>
                <div className={cx('flex items-center rounded-lg', selected === f.id ? 'bg-accent-soft' : 'hover:bg-surface-2')}>
                  <button type="button" onClick={() => toggle(f.id)} className="rounded p-2 text-muted" aria-label={open ? 'Daralt' : 'Genişlet'} aria-expanded={open}>
                    {open ? <ChevronDown className="size-4" /> : <ChevronRight className="size-4" />}
                  </button>
                  <button type="button" onClick={() => onSelect(f.id)} className="flex min-w-0 flex-1 items-center gap-2 py-2 pr-2.5 text-left text-sm">
                    <Badge tone={f.kind === 'Main' ? 'accent' : 'neutral'}>{f.shortCode}</Badge>
                    <span className={cx('min-w-0 flex-1 truncate', selected === f.id && 'font-medium')} title={f.templateName}>
                      {f.templateName}
                    </span>
                    <IssueDot count={issues.length} />
                  </button>
                </div>
                {open && (
                  <ul className="mb-1 ml-6 border-l border-border pl-2">
                    {f.source && <li className="px-2 py-1 text-[11px] text-muted">“{f.source}” seçimiyle</li>}
                    {f.schema.sections.map((s) => {
                      const n = issues.filter((i) => i.sectionId === s.id).length
                      return (
                        <li key={s.id}>
                          <button type="button" onClick={() => onSelect(f.id, s.id)} className="flex w-full items-center gap-2 rounded-md px-2 py-1.5 text-left text-xs text-muted hover:bg-surface-2 hover:text-text">
                            <span className="min-w-0 flex-1 truncate">{s.title}</span>
                            <IssueDot count={n} small />
                          </button>
                        </li>
                      )
                    })}
                    <li className="px-2 pt-1 text-[11px] text-muted tabular-nums">
                      {prog.filled}/{prog.total} alan dolu
                    </li>
                  </ul>
                )}
              </li>
            )
          })}
        </ul>
      </nav>
      {detail.warnings.length > 0 && (
        <div className="border-t border-border px-3 py-3">
          {detail.warnings.map((w) => (
            <p key={w} className="flex gap-1.5 py-0.5 text-xs text-warn">
              <AlertTriangle className="mt-0.5 size-3.5 shrink-0" />
              {w}
            </p>
          ))}
        </div>
      )}
      <div className="border-t border-border p-3">
        <p className="mb-2 text-center text-xs text-muted">
          {detail.issues.length === 0 ? 'Kart gönderime hazır.' : `Gönderimden önce ${detail.issues.length} eksik giderilmeli.`}
        </p>
        {footer}
      </div>
    </Card>
  )
}

function IssueDot({ count, small }: { count: number; small?: boolean }) {
  if (!count) return <Check className={cx('shrink-0 text-ok', small ? 'size-3' : 'size-4')} aria-label="Eksik yok" />
  return (
    <span className={cx('inline-flex shrink-0 items-center gap-0.5 rounded-full bg-danger-soft px-1.5 font-medium text-danger tabular-nums', small ? 'text-[10px]' : 'text-xs')} title={`${count} eksik`}>
      <CircleAlert className={small ? 'size-2.5' : 'size-3'} />
      {count}
    </span>
  )
}

function HeaderPanel({
  detail,
  issues,
  onSave,
  saving,
}: {
  detail: PermitDetail
  issues: PermitDetail['issues']
  onSave: (body: HeaderBody) => Promise<unknown>
  saving: boolean
}) {
  const initial = useMemo(
    () => ({
      title: detail.title,
      workDate: detail.workDate,
      startTime: detail.startTime,
      endTime: detail.endTime,
      memberIds: detail.members.map((m) => m.userId),
      leaderId: detail.members.find((m) => m.isLeader)?.userId ?? null,
    }),
    [detail],
  )
  const [form, setForm] = useState<HeaderBody>(initial)
  useEffect(() => setForm(initial), [initial])
  const changed = JSON.stringify(form) !== JSON.stringify(initial)

  const candidates = useQuery({ queryKey: ['permit-candidates', detail.id], queryFn: () => api.get<Candidate[]>(`/api/permits/${detail.id}/candidates`) })
  // Ekipte olup artık aday listesinde olmayanlar (askıya alınan vb.) da görünür kalsın ki çıkarılabilsin.
  const people = [
    ...(candidates.data ?? []),
    ...detail.members.filter((m) => !candidates.data?.some((c) => c.id === m.userId)).map((m) => ({ id: m.userId, fullName: m.fullName, email: m.email, ineligible: true })),
  ] as (Candidate & { ineligible?: boolean })[]

  function toggleMember(id: string) {
    setForm((f) => {
      const has = f.memberIds.includes(id)
      const memberIds = has ? f.memberIds.filter((x) => x !== id) : [...f.memberIds, id]
      const leaderId = has && f.leaderId === id ? null : (f.leaderId ?? (has ? null : id))
      return { ...f, memberIds, leaderId }
    })
  }

  return (
    <div className="space-y-5">
      {issues.length > 0 && (
        <Alert>
          <ul className="list-inside list-disc">
            {issues.map((i, n) => (
              <li key={n}>{i.message}</li>
            ))}
          </ul>
        </Alert>
      )}
      <Card className="p-5">
        <h2 className="font-semibold">Kart bilgileri</h2>
        <div className="mt-4 space-y-4">
          <Field label="Kısa başlık" required>
            {(id) => <Input id={id} value={form.title} maxLength={200} onChange={(e) => setForm({ ...form, title: e.target.value })} />}
          </Field>
          <div className="grid gap-4 sm:grid-cols-3">
            <Field label="Tarih" required>
              {(id) => <Input id={id} type="date" value={form.workDate} min={factoryToday()} max={factoryToday(90)} onChange={(e) => setForm({ ...form, workDate: e.target.value })} />}
            </Field>
            <Field label="Başlangıç" required>
              {(id) => <Input id={id} type="time" value={form.startTime} onChange={(e) => setForm({ ...form, startTime: e.target.value })} />}
            </Field>
            <Field label="Bitiş" required>
              {(id) => <Input id={id} type="time" value={form.endTime} onChange={(e) => setForm({ ...form, endTime: e.target.value })} />}
            </Field>
          </div>
        </div>
      </Card>

      <Card className="p-5">
        <div className="flex flex-wrap items-baseline justify-between gap-2">
          <h2 className="font-semibold">İşi yapacak ekip</h2>
          <span className="text-sm text-muted">{form.memberIds.length} kişi seçili</span>
        </div>
        <p className="mt-1 text-sm text-muted">
          Yalnızca {detail.company.name} firmasının aktif çalışanları seçilebilir. Ekip lideri ek formlardaki “işi yapacak ekip lideri” beyanını verir. Her çalışan izni kendi hesabından okuyup imzalayacak.
        </p>
        <div className="mt-4">
          {candidates.isPending ? (
            <Spinner />
          ) : candidates.error ? (
            <Alert>{errorMessage(candidates.error)}</Alert>
          ) : people.length === 0 ? (
            <p className="rounded-lg bg-surface-2 px-4 py-3 text-sm text-muted">Firmada onaylı çalışan yok. Çalışanlar kayıt olup admin onayı aldıktan sonra burada görünür.</p>
          ) : (
            <ul className="divide-y divide-border rounded-lg border border-border">
              {people.map((p) => {
                const on = form.memberIds.includes(p.id)
                return (
                  <li key={p.id} className="flex flex-wrap items-center gap-3 px-3 py-2.5">
                    <label className="flex min-w-0 flex-1 cursor-pointer items-center gap-3">
                      <input type="checkbox" className="accent-[var(--color-accent)]" checked={on} onChange={() => toggleMember(p.id)} aria-label={`${p.fullName} ekipte`} />
                      <span className="min-w-0">
                        <span className="block text-sm font-medium">{p.fullName}</span>
                        <span className="block truncate text-xs text-muted">{p.email}</span>
                      </span>
                      {p.ineligible && <Badge tone="danger">Artık aktif değil</Badge>}
                    </label>
                    {on && (
                      <label className="flex items-center gap-1.5 text-xs text-muted">
                        <input
                          type="radio"
                          name="leader"
                          className="accent-[var(--color-accent)]"
                          checked={form.leaderId === p.id}
                          onChange={() => setForm({ ...form, leaderId: p.id })}
                          aria-label={`${p.fullName} ekip lideri`}
                        />
                        Ekip lideri
                      </label>
                    )}
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      </Card>

      <div className="flex justify-end gap-2">
        {changed && (
          <Button variant="secondary" onClick={() => setForm(initial)}>
            Geri al
          </Button>
        )}
        <Button disabled={!changed} loading={saving && changed} onClick={() => onSave(form).catch(() => undefined)}>
          Kart bilgilerini kaydet
        </Button>
      </div>
    </div>
  )
}
