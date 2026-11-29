import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, ArrowLeft, CheckCircle2, Printer, Send } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { FormRenderer } from '@/components/form/FormRenderer'
import { Alert, Badge, Button, Card, Spinner } from '@/components/ui'
import { api, ApiError, errorMessage } from '@/lib/api'
import { fmtDate, fmtDateTime } from '@/lib/format'
import type { Issue } from '@/lib/forms'
import { PERMIT_STATUS_LABELS, permitStatusTone, type PermitDetail } from '@/lib/types'
import { WorkflowPanel } from './WorkflowPanel'

/** Kartın tamamı: başlık bilgileri, ekip, ana form ve tüm ek formlar; boş alanlar ve bekleyen imzalar dahil. */
function PermitDocument({ permit }: { permit: PermitDetail }) {
  return (
    <div className="space-y-6">
      <Card className="p-5">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div>
            <p className="font-mono text-sm text-muted">Seri No {permit.serialNo}</p>
            <h2 className="mt-0.5 text-lg font-semibold">{permit.title}</h2>
          </div>
          <Badge tone={permitStatusTone(permit.status)}>{PERMIT_STATUS_LABELS[permit.status]}</Badge>
        </div>
        <dl className="mt-4 grid gap-x-6 gap-y-2 text-sm sm:grid-cols-2 lg:grid-cols-4">
          <div>
            <dt className="text-muted">Firma</dt>
            <dd className="font-medium">{permit.company.name}</dd>
          </div>
          <div>
            <dt className="text-muted">Çalışma tarihi</dt>
            <dd className="font-medium">{fmtDate(permit.workDate)}</dd>
          </div>
          <div>
            <dt className="text-muted">Saat</dt>
            <dd className="font-medium">
              {permit.startTime}–{permit.endTime}
            </dd>
          </div>
          <div>
            <dt className="text-muted">Hazırlayan</dt>
            <dd className="font-medium">{permit.createdByName ?? '—'}</dd>
          </div>
          {permit.submittedAt && (
            <div className="sm:col-span-2">
              <dt className="text-muted">Gönderim</dt>
              <dd className="font-medium">
                {fmtDateTime(permit.submittedAt)} — {permit.submittedByName} (belge sürümü {permit.submittedRevision})
              </dd>
            </div>
          )}
        </dl>
        <div className="mt-4">
          <p className="text-sm text-muted">İşi yapacak ekip</p>
          {permit.members.length === 0 ? (
            <p className="text-sm text-muted">—</p>
          ) : (
            <ul className="mt-1 flex flex-wrap gap-1.5">
              {permit.members.map((m) => (
                <li key={m.userId}>
                  <Badge tone={m.eligible ? (m.isLeader ? 'accent' : 'neutral') : 'danger'}>
                    {m.fullName}
                    {m.isLeader && ' · ekip lideri'}
                  </Badge>
                </li>
              ))}
            </ul>
          )}
        </div>
        {permit.warnings.length > 0 && (
          <div className="mt-4 space-y-1">
            {permit.warnings.map((w) => (
              <p key={w} className="flex gap-1.5 text-sm text-warn">
                <AlertTriangle className="mt-0.5 size-4 shrink-0" />
                {w}
              </p>
            ))}
          </div>
        )}
      </Card>

      {permit.forms.map((f) => (
        <article key={f.id} className="break-inside-avoid-page">
          <div className="mb-3 flex flex-wrap items-baseline gap-x-3 gap-y-1 border-b-2 border-brand pb-2">
            <Badge tone={f.kind === 'Main' ? 'accent' : 'neutral'}>{f.shortCode}</Badge>
            <h2 className="text-lg font-semibold">{f.schema.title}</h2>
            <span className="text-xs text-muted">
              {f.schema.documentNo && `${f.schema.documentNo} · `}şablon v{f.version}
              {f.source && ` · “${f.source}” seçimiyle bağlandı`}
            </span>
          </div>
          <FormRenderer schema={f.schema} data={f.data} readOnly sectionAnchorPrefix={`doc-${f.id}`} />
        </article>
      ))}
    </div>
  )
}

function DocumentToolbar({ permit, back }: { permit: PermitDetail; back: { to: string; label: string } }) {
  return (
    <div className="mb-5 flex flex-wrap items-center justify-between gap-3 print:hidden">
      <Link to={back.to} className="inline-flex items-center gap-1.5 text-sm text-muted hover:text-text">
        <ArrowLeft className="size-4" /> {back.label}
      </Link>
      <Button variant="secondary" onClick={() => window.print()}>
        <Printer className="size-4" /> Yazdır / PDF
      </Button>
      <span className="sr-only">{permit.serialNo}</span>
    </div>
  )
}

/** Gönderilmiş, iptal edilmiş veya kullanıcının düzenleyemediği kartlar: üstte onay akışı, altta belgenin tamamı. */
export function PermitDocumentPage({ permit }: { permit: PermitDetail }) {
  return (
    <>
      <DocumentToolbar permit={permit} back={{ to: '/izinler', label: 'İş izinleri' }} />
      {permit.status === 'Draft' && permit.workflow.returnReason && (
        <div className="mb-5 print:hidden">
          <Alert tone="warn">Mühendis düzeltme için iade etti: {permit.workflow.returnReason}</Alert>
        </div>
      )}
      {permit.status !== 'Draft' && permit.status !== 'Cancelled' && <WorkflowPanel permit={permit} />}
      <PermitDocument permit={permit} />
    </>
  )
}

/** /izinler/:id/onizleme — gönderimden önce kartın tam hâli ve son onay. */
export function PermitPreviewPage() {
  const { id } = useParams()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [confirmed, setConfirmed] = useState(false)
  const [serverIssues, setServerIssues] = useState<Issue[] | null>(null)

  // Önizleme her açılışta sunucudan taze yüklenir; gönderim bu yüklemenin sürümüyle yapılır.
  const permit = useQuery({ queryKey: ['permit', id, 'preview'], queryFn: () => api.get<PermitDetail>(`/api/permits/${id}`), gcTime: 0 })

  const submit = useMutation({
    mutationFn: () => api.post<PermitDetail>(`/api/permits/${id}/submit`, { revision: permit.data!.revision }),
    onSuccess: (p) => {
      qc.setQueryData(['permit', id], p)
      qc.invalidateQueries({ queryKey: ['permits'] })
      navigate(`/izinler/${id}`, { replace: true })
      window.scrollTo({ top: 0 })
    },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'incomplete' && Array.isArray(e.details)) setServerIssues(e.details as Issue[])
      if (e instanceof ApiError && e.code === 'stale_revision') {
        // İçerik değişti: önizlemeyi yenile ve kullanıcıdan yeniden kontrol etmesini iste.
        setConfirmed(false)
        setServerIssues(null)
        void permit.refetch()
      }
    },
  })
  const staleMessage =
    submit.error instanceof ApiError && submit.error.code === 'stale_revision'
      ? 'Kart siz önizlerken değişti. Önizleme son hâliyle yenilendi; belgeyi tekrar kontrol edip onaylayın.'
      : null

  if (permit.isPending) return <Spinner />
  if (permit.error) return <Alert>{errorMessage(permit.error)}</Alert>
  const p = permit.data
  if (!p.canEdit) return <PermitDocumentPage permit={p} />

  const issues = serverIssues ?? p.issues
  const formName = (formId: string | null) => (formId ? p.forms.find((f) => f.id === formId)?.templateName : 'Kart bilgileri ve ekip')

  return (
    <>
      <DocumentToolbar permit={p} back={{ to: `/izinler/${p.id}`, label: 'Düzenlemeye dön' }} />
      <div className="mb-5">
        <h1 className="text-xl font-semibold tracking-tight sm:text-2xl">Tam kart önizleme</h1>
        <p className="mt-1 text-sm text-muted">
          Gönderilecek belgenin tamamı aşağıdadır: boş alanlar ve henüz atılmamış imzalar dahil. Gönderildikten sonra kart değiştirilemez ve mühendis kontrolüne düşer.
        </p>
      </div>

      {issues.length > 0 ? (
        <Card className="mb-6 border-danger/40 p-5 print:hidden">
          <p className="font-semibold text-danger">Gönderimden önce giderilmesi gereken {issues.length} eksik var</p>
          <ul className="mt-3 space-y-1.5 text-sm">
            {issues.map((i, n) => (
              <li key={n} className="flex flex-wrap gap-x-2">
                <span className="text-muted">{formName(i.formId)} ›</span>
                <span>{i.message}</span>
                <Link
                  className="text-accent hover:underline"
                  to={i.formId ? `/izinler/${p.id}?form=${i.formId}&section=${i.sectionId ?? ''}` : `/izinler/${p.id}`}
                >
                  Düzelt
                </Link>
              </li>
            ))}
          </ul>
        </Card>
      ) : (
        <div className="mb-6 print:hidden">
          <Alert tone="ok">Zorunlu alanların tamamı dolu. Belgeyi baştan sona kontrol edip gönderimi onaylayın.</Alert>
        </div>
      )}

      <PermitDocument permit={p} />

      <Card className="sticky bottom-4 mt-8 p-4 shadow-lg print:hidden">
        {submit.error && (
          <div className="mb-3">
            <Alert tone={staleMessage ? 'warn' : 'danger'}>{staleMessage ?? errorMessage(submit.error)}</Alert>
          </div>
        )}
        <div className="flex flex-wrap items-center justify-between gap-3">
          <label className="flex items-start gap-2.5 text-sm">
            <input type="checkbox" className="mt-0.5 accent-[var(--color-accent)]" checked={confirmed} disabled={issues.length > 0} onChange={(e) => setConfirmed(e.target.checked)} />
            <span>
              Kartın tamamını kontrol ettim; bilgilerin doğru olduğunu onaylıyorum.
              <span className="block text-xs text-muted">Belge sürümü {p.revision} gönderilecek.</span>
            </span>
          </label>
          <div className="flex gap-2">
            <Button variant="secondary" onClick={() => navigate(`/izinler/${p.id}`)}>
              Düzenlemeye dön
            </Button>
            <Button disabled={!confirmed || issues.length > 0} loading={submit.isPending} onClick={() => submit.mutate()}>
              {issues.length ? <Send className="size-4" /> : <CheckCircle2 className="size-4" />}
              Gönderimi onayla
            </Button>
          </div>
        </div>
      </Card>
    </>
  )
}
