import { useMutation, useQueryClient } from '@tanstack/react-query'
import { AlertOctagon, Check, CircleDot, Clock, Flame, History, Hourglass, PauseCircle, PenLine, ShieldCheck } from 'lucide-react'
import { useEffect, useState, type ReactNode } from 'react'
import { PhotoPicker } from '@/components/PhotoPicker'
import { SignaturePad } from '@/components/SignaturePad'
import { Alert, Badge, Button, Card, Field, Input, Modal, Textarea, cx } from '@/components/ui'
import { api, ApiError, errorMessage } from '@/lib/api'
import { fmtDateTime } from '@/lib/format'
import {
  PERMIT_STATUS_LABELS,
  ROLE_LABELS,
  permitStatusTone,
  type ApprovalInfo,
  type ApprovalKind,
  type PermitDetail,
  type PermitEventType,
  type WorkflowStep,
} from '@/lib/types'

const fileUrl = (permitId: string, fileId: string) => `/api/permits/${permitId}/files/${fileId}`
const time = (iso: string) => new Date(iso).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' })

function useNow(intervalMs = 15_000) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), intervalMs)
    return () => clearInterval(t)
  }, [intervalMs])
  return now
}

function fmtDuration(ms: number) {
  const mins = Math.max(0, Math.ceil(ms / 60_000))
  if (mins < 60) return `${mins} dk`
  const h = Math.floor(mins / 60)
  const m = mins % 60
  return m ? `${h} sa ${m} dk` : `${h} sa`
}

const EVENT_LABELS: Record<PermitEventType, string> = {
  Submitted: 'Gönderildi',
  Returned: 'Mühendis iade etti',
  Rejected: 'Mühendis reddetti',
  Reviewed: 'Mühendis kontrolü tamam',
  WorkerSigned: 'Çalışan imzaladı',
  Approved: 'Onay verildi',
  Activated: 'İzin aktif oldu',
  Stopped: 'Durduruldu',
  AlarmStopped: 'Acil durum alarmıyla durduruldu',
  RestartSigned: 'Yeniden başlatma imzası',
  Restarted: 'Yeniden başlatıldı',
  ExtensionRequested: 'Uzatma talep edildi',
  Extended: 'Uzatma onaylandı',
  Expired: 'Süresi doldu',
  CloseSigned: 'Kapanış imzası',
  Closed: 'Kapandı',
  PostCheck: 'Sıcak işlem sonrası kontrol',
}

/** Kart sayfasının üstündeki onay akışı: durum, süre, sıradaki adım, kullanıcının yapabileceği işlemler ve geçmiş. */
export function WorkflowPanel({ permit }: { permit: PermitDetail }) {
  const wf = permit.workflow
  const now = useNow()
  const live = ['Submitted', 'TeamSigning', 'SiteApproval', 'Ready', 'Active', 'Stopped', 'Expired'].includes(permit.status)

  return (
    <div className="mb-6 space-y-4 print:hidden">
      <Card className="p-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={permitStatusTone(permit.status)}>{PERMIT_STATUS_LABELS[permit.status]}</Badge>
            <span className="text-sm text-muted">
              {time(wf.startsAt)}–{time(wf.endsAt)}
              {wf.originalEndTime && ` (ilk plan ${wf.originalEndTime}, uzatıldı)`}
              {wf.cycle > 1 && ` · onay turu ${wf.cycle}`}
            </span>
          </div>
          {live && <Countdown permit={permit} now={now} />}
        </div>

        {permit.status === 'Rejected' && wf.rejectReason && (
          <div className="mt-4">
            <Alert>Mühendis reddetti: {wf.rejectReason}</Alert>
          </div>
        )}
        {wf.stop && (
          <div className="mt-4">
            <Alert tone="danger">
              <p className="font-medium">
                {wf.stop.byAlarm ? 'Acil durum alarmıyla durduruldu' : 'Durduruldu'} — {wf.stop.byName} ({wf.stop.role && ROLE_LABELS[wf.stop.role]}), {fmtDateTime(wf.stop.at)}
              </p>
              <p>{wf.stop.reason}</p>
              {wf.stop.firstSignerName ? (
                <p className="mt-1">
                  Düzeltme: {wf.stop.correction} — ilk imza {wf.stop.firstSignerName}. İkinci imza bekleniyor.
                </p>
              ) : (
                <p className="mt-1 text-xs">
                  Devam için düzeltme fotoğrafı ve iki ayrı yetkilinin imzası gerekir
                  {wf.stop.byAlarm ? ' (bir alan sorumlusu ve bir İSG uzmanı).' : ' (durduran kişi ve diğer rol).'}
                </p>
              )}
            </Alert>
          </div>
        )}
        {wf.pendingExtension && (
          <div className="mt-4">
            <Alert tone="warn">
              Uzatma talebi: yeni bitiş <strong>{wf.pendingExtension.newEndTime}</strong> — {wf.pendingExtension.byName}. Gerekçe: {wf.pendingExtension.reason}. Vardiya mühendisi onayı
              bekleniyor.
            </Alert>
          </div>
        )}
        {wf.closeFirstName && permit.status !== 'Closed' && (
          <div className="mt-4">
            <Alert tone="info">
              Kapanış: {wf.closeFirstName} ({wf.closeFirstRole && ROLE_LABELS[wf.closeFirstRole]}) imzaladı; {wf.closeFirstRole === 'AreaOwner' ? 'işi yapacak yetkilinin' : 'alan sorumlusunun'}{' '}
              imzası bekleniyor.
            </Alert>
          </div>
        )}
      </Card>

      {wf.actions.length > 0 && <Actions permit={permit} />}

      <Card className="p-5">
        <h2 className="mb-4 font-semibold">Onay sırası</h2>
        <ol className="space-y-0">
          {wf.steps.map((s, i) => (
            <Step key={s.key} step={s} permitId={permit.id} last={i === wf.steps.length - 1} />
          ))}
        </ol>
      </Card>

      {wf.postChecks.length > 0 && (
        <Card className="p-5">
          <h2 className="mb-3 flex items-center gap-2 font-semibold">
            <Flame className="size-4 text-warn" /> Sıcak işlem sonrası yangın kontrolleri
          </h2>
          <ul className="space-y-2 text-sm">
            {wf.postChecks.map((c) => (
              <li key={c.minutes} className="flex flex-wrap items-center justify-between gap-2">
                <span>{c.minutes === 60 ? 'İş bitiminden 60 dk sonra' : 'İş bitiminden 3 saat sonra (son kontrol)'}</span>
                {c.done ? (
                  <Badge tone="ok">
                    {c.byName} · {c.at && time(c.at)}
                  </Badge>
                ) : (
                  <Badge tone={Date.parse(c.dueAt) <= now ? 'warn' : 'neutral'}>{Date.parse(c.dueAt) <= now ? 'Yapılmalı' : `${time(c.dueAt)} itibarıyla`}</Badge>
                )}
              </li>
            ))}
          </ul>
        </Card>
      )}

      {wf.events.length > 0 && (
        <details className="rounded-xl border border-border bg-surface">
          <summary className="flex cursor-pointer items-center gap-2 px-5 py-3 font-semibold">
            <History className="size-4 text-muted" /> Kart geçmişi ({wf.events.length})
          </summary>
          <ol className="space-y-3 border-t border-border px-5 py-4 text-sm">
            {wf.events.map((e, i) => (
              <li key={i} className="flex gap-3">
                <span className="w-28 shrink-0 text-xs text-muted tabular-nums">{fmtDateTime(e.at)}</span>
                <div className="min-w-0">
                  <p className="font-medium">
                    {EVENT_LABELS[e.type]}
                    {e.userName && <span className="font-normal text-muted"> — {e.userName}{e.role && ` (${ROLE_LABELS[e.role]})`}</span>}
                  </p>
                  {e.note && <p className="text-muted">{e.note}</p>}
                  <Evidence permitId={permit.id} signatureId={e.signatureId} photos={e.data?.photos ?? []} />
                </div>
              </li>
            ))}
          </ol>
        </details>
      )}
    </div>
  )
}

function Countdown({ permit, now }: { permit: PermitDetail; now: number }) {
  const wf = permit.workflow
  const start = Date.parse(wf.startsAt)
  const end = Date.parse(wf.endsAt)
  const windowEnd = Date.parse(wf.windowEndsAt)
  let chip: ReactNode = null
  if (permit.status === 'Ready' || (['Submitted', 'TeamSigning', 'SiteApproval'].includes(permit.status) && now < start))
    chip = <Chip tone="info" icon={<Hourglass className="size-4" />}>Başlamasına {fmtDuration(start - now)}</Chip>
  else if (permit.status === 'Active')
    chip = (
      <Chip tone={end - now <= 10 * 60_000 ? 'danger' : end - now <= 30 * 60_000 ? 'warn' : 'ok'} icon={<Clock className="size-4" />}>
        Bitişe {fmtDuration(end - now)}
      </Chip>
    )
  else if (permit.status === 'Expired' && wf.activatedAt && now < windowEnd)
    chip = <Chip tone="warn" icon={<Clock className="size-4" />}>Çalışma durdu · uzatma için son {fmtDuration(windowEnd - now)}</Chip>
  else if (['Submitted', 'TeamSigning', 'SiteApproval'].includes(permit.status) && now < end)
    chip = <Chip tone="warn" icon={<Clock className="size-4" />}>Saat başladı; onaylar tamamlanınca aktifleşir</Chip>
  return chip
}

function Chip({ tone, icon, children }: { tone: 'ok' | 'warn' | 'danger' | 'info'; icon: ReactNode; children: ReactNode }) {
  const cls = { ok: 'bg-ok-soft text-ok', warn: 'bg-warn-soft text-warn', danger: 'bg-danger-soft text-danger', info: 'bg-info-soft text-info' }[tone]
  return <span className={cx('inline-flex items-center gap-1.5 rounded-full px-3 py-1 text-sm font-medium tabular-nums', cls)}>{icon}{children}</span>
}

function Evidence({ permitId, signatureId, photos }: { permitId: string; signatureId: string | null; photos: string[] }) {
  if (!signatureId && photos.length === 0) return null
  return (
    <div className="mt-1.5 flex flex-wrap items-center gap-2">
      {signatureId && (
        <img src={fileUrl(permitId, signatureId)} alt="İmza" className="h-10 rounded border border-border bg-white px-1" loading="lazy" />
      )}
      {photos.map((p) => (
        <a key={p} href={fileUrl(permitId, p)} target="_blank" rel="noreferrer">
          <img src={fileUrl(permitId, p)} alt="Saha fotoğrafı" className="size-14 rounded border border-border object-cover" loading="lazy" />
        </a>
      ))}
    </div>
  )
}

function Step({ step, permitId, last }: { step: WorkflowStep; permitId: string; last: boolean }) {
  const icon =
    step.status === 'done' ? (
      <span className="grid size-7 place-items-center rounded-full bg-ok text-white"><Check className="size-4" /></span>
    ) : step.status === 'current' ? (
      <span className="grid size-7 place-items-center rounded-full bg-accent text-brand"><CircleDot className="size-4" /></span>
    ) : (
      <span className="grid size-7 place-items-center rounded-full border border-border text-muted"><CircleDot className="size-3.5" /></span>
    )
  return (
    <li className="relative flex gap-3 pb-5 last:pb-0">
      {!last && <span className="absolute top-8 bottom-0 left-3.5 w-px bg-border" aria-hidden />}
      <div className="shrink-0">{icon}</div>
      <div className="min-w-0 flex-1 pt-0.5">
        <div className="flex flex-wrap items-center gap-2">
          <p className={cx('font-medium', step.status === 'pending' && 'text-muted')}>{step.label}</p>
          <Badge>{ROLE_LABELS[step.role]}</Badge>
          {step.status === 'current' && <Badge tone="accent">Sırada</Badge>}
        </div>
        {step.reason && <p className="mt-0.5 text-xs text-muted">Neden gerekli: {step.reason}</p>}
        {step.approvals.map((a) => (
          <ApprovalLine key={a.userId + a.at} a={a} permitId={permitId} />
        ))}
        {step.waiting.length > 0 && step.status === 'current' && <p className="mt-1 text-xs text-muted">Bekleniyor: {step.waiting.join(', ')}</p>}
      </div>
    </li>
  )
}

function ApprovalLine({ a, permitId }: { a: ApprovalInfo; permitId: string }) {
  return (
    <div className="mt-1.5 text-sm">
      <p>
        {a.userName} <span className="text-muted">· {fmtDateTime(a.at)}</span>
        {a.comment && <span className="text-muted"> — {a.comment}</span>}
      </p>
      {a.measurements && (
        <p className="text-xs text-muted">
          Ölçüm: O₂ %{a.measurements.oksijen} · sıcaklık {a.measurements.sicaklik} °C{a.measurements.lel != null && ` · LEL %${a.measurements.lel}`}
        </p>
      )}
      <Evidence permitId={permitId} signatureId={a.signatureId} photos={a.photos} />
    </div>
  )
}

// ---------------------------------------------------------------- işlemler

/** Bir akış işlemini gönderir; başarılıysa kartı günceller, durum değişmişse son hâli yükler. */
function useAction(permit: PermitDetail) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: ({ path, body }: { path: string; body: Record<string, unknown> }) =>
      api.post<PermitDetail>(`/api/permits/${permit.id}/${path}`, { ...body, stateVersion: permit.workflow.stateVersion }),
    onSuccess: (p) => {
      qc.setQueryData(['permit', permit.id], p)
      qc.invalidateQueries({ queryKey: ['inbox'] })
      qc.invalidateQueries({ queryKey: ['permits'] })
    },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'stale_state') qc.invalidateQueries({ queryKey: ['permit', permit.id] })
    },
  })
}

function Actions({ permit }: { permit: PermitDetail }) {
  const a = permit.workflow.actions
  const approve = a.find((x) => x.startsWith('approve:'))
  return (
    <Card className="border-accent/60 p-5">
      <h2 className="mb-4 flex items-center gap-2 font-semibold">
        <PenLine className="size-4 text-accent" /> Sizden beklenen
      </h2>
      <div className="space-y-6">
        {a.includes('review') && <ReviewAction permit={permit} mode="review" />}
        {a.includes('revise') && <ReviewAction permit={permit} mode="revise" />}
        {a.includes('sign') && <SignAction permit={permit} />}
        {approve && <ApproveAction permit={permit} kind={approve.slice(8) as ApprovalKind} />}
        {a.includes('restart') && <RestartAction permit={permit} />}
        {a.includes('extend-confirm') && <ExtendConfirmAction permit={permit} />}
        {a.includes('extend-request') && <ExtendRequestAction permit={permit} />}
        {a.includes('close') && <CloseAction permit={permit} />}
        {a.includes('post-check-60') && <PostCheckAction permit={permit} minutes={60} />}
        {a.includes('post-check-180') && <PostCheckAction permit={permit} minutes={180} />}
        {a.includes('stop') && <StopAction permit={permit} />}
      </div>
    </Card>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="space-y-3 border-t border-border pt-5 first:border-0 first:pt-0">
      <h3 className="text-sm font-semibold">{title}</h3>
      {children}
    </section>
  )
}

function ErrorBox({ error }: { error: unknown }) {
  if (!error) return null
  const stale = error instanceof ApiError && error.code === 'stale_state'
  return <Alert tone={stale ? 'warn' : 'danger'}>{stale ? 'Kartın durumu siz bakarken değişti; güncel hâli yüklendi. Kontrol edip tekrar deneyin.' : errorMessage(error)}</Alert>
}

function ReviewAction({ permit, mode }: { permit: PermitDetail; mode: 'review' | 'revise' }) {
  const act = useAction(permit)
  const [comment, setComment] = useState('')
  const send = (decision: string) => act.mutate({ path: 'review', body: { decision, comment } })
  return (
    <Section title={mode === 'review' ? 'Mühendis kontrolü' : 'Tam onaydan önce revizyon'}>
      <p className="text-sm text-muted">
        {mode === 'review'
          ? 'Kartın tamamını aşağıda inceleyin. Uygunsa onaylayın; düzeltme gerekiyorsa gerekçesiyle iade edin.'
          : 'İzin aktifleşmeden önce gerekirse kartı iade edebilir veya reddedebilirsiniz. İade, alınmış tüm onayları sıfırlar.'}
      </p>
      <Field label="Not / gerekçe" hint="İade ve ret için zorunlu; firma yetkilisi bu notu görür.">
        {(id) => <Textarea id={id} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={1000} />}
      </Field>
      <ErrorBox error={act.error} />
      <div className="flex flex-wrap gap-2">
        {mode === 'review' && (
          <Button loading={act.isPending} onClick={() => send('approve')}>
            <ShieldCheck className="size-4" /> Kontrol edildi, onayla
          </Button>
        )}
        <Button variant="secondary" disabled={!comment.trim()} loading={act.isPending} onClick={() => send('return')}>
          Düzeltme için iade et
        </Button>
        <Button variant="ghost" className="text-danger" disabled={!comment.trim()} loading={act.isPending} onClick={() => send('reject')}>
          Reddet
        </Button>
      </div>
    </Section>
  )
}

function SignAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const [read, setRead] = useState(false)
  const [sig, setSig] = useState<string | null>(null)
  return (
    <Section title="Çalışan beyanı ve imzası">
      <p className="text-sm text-muted">
        Aşağıdaki kartın tamamını okuyun: işin tanımı, riskler, alınacak önlemler, KKD ve ek izinler. İmzanız yalnızca kendi hesabınızdan atılır.
      </p>
      <label className="flex items-start gap-2.5 rounded-lg bg-surface-2 px-3 py-2.5 text-sm">
        <input type="checkbox" className="mt-0.5 accent-[var(--color-accent)]" checked={read} onChange={(e) => setRead(e.target.checked)} />
        <span>
          <strong>Okudum ve onaylıyorum.</strong> Operasyona ilişkin riskler tarafıma aktarıldı. İş izninde belirtilen tüm şartlara uyacağımı, güvenlik şartlarını ihlal etmeyeceğimi beyan
          ederim.
        </span>
      </label>
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button disabled={!read || !sig} loading={act.isPending} onClick={() => act.mutate({ path: 'sign', body: { confirm: read, signature: sig } })}>
        İmzala
      </Button>
    </Section>
  )
}

function ApproveAction({ permit, kind }: { permit: PermitDetail; kind: ApprovalKind }) {
  const act = useAction(permit)
  const step = permit.workflow.steps.find((s) => s.key === kind)!
  const [sig, setSig] = useState<string | null>(null)
  const [photos, setPhotos] = useState<string[]>([])
  const [comment, setComment] = useState('')
  const [m, setM] = useState({ oksijen: '', lel: '', sicaklik: '' })
  const needs = permit.workflow.needsMeasurements
  const num = (s: string) => (s.trim() === '' ? null : Number(s.replace(',', '.')))

  return (
    <Section title={`${step.label} onayı`}>
      <p className="text-sm text-muted">
        Sahada kontrol edip onaylayın. Fiziki kontrol gerektiren onay uzaktan verilmemelidir; fotoğrafları onay anında sahada çekin.
        {step.reason && ` Bu onay gerekli çünkü: ${step.reason}.`}
      </p>
      {needs && (
        <div className="rounded-lg border border-border p-3">
          <p className="mb-2 text-sm font-medium">Kapalı alan giriş öncesi ölçümler</p>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Oksijen (%)" required hint="%19,5–23,5">
              {(id) => <Input id={id} inputMode="decimal" value={m.oksijen} onChange={(e) => setM({ ...m, oksijen: e.target.value })} />}
            </Field>
            <Field label="Sıcaklık (°C)" required hint="13–35 °C">
              {(id) => <Input id={id} inputMode="decimal" value={m.sicaklik} onChange={(e) => setM({ ...m, sicaklik: e.target.value })} />}
            </Field>
            <Field label="LEL (%)">
              {(id) => <Input id={id} inputMode="decimal" value={m.lel} onChange={(e) => setM({ ...m, lel: e.target.value })} />}
            </Field>
          </div>
        </div>
      )}
      <PhotoPicker value={photos} onChange={setPhotos} />
      <Field label="Not">
        {(id) => <Input id={id} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={1000} />}
      </Field>
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button
        disabled={!sig || photos.length === 0}
        loading={act.isPending}
        onClick={() =>
          act.mutate({
            path: 'approve',
            body: {
              kind,
              signature: sig,
              photos,
              comment,
              measurements: needs ? { oksijen: num(m.oksijen), lel: num(m.lel), sicaklik: num(m.sicaklik) } : null,
            },
          })
        }
      >
        <ShieldCheck className="size-4" /> Onayla
      </Button>
    </Section>
  )
}

function StopAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  return (
    <Section title="Uygunsuzluk">
      <p className="text-sm text-muted">Sahada uygunsuzluk görürseniz çalışmayı durdurun. Devam için düzeltme fotoğrafı ve iki ayrı yetkilinin imzası gerekir.</p>
      <Button variant="danger" onClick={() => setOpen(true)}>
        <PauseCircle className="size-4" /> Çalışmayı durdur
      </Button>
      <Modal
        open={open}
        onClose={() => setOpen(false)}
        title="Çalışmayı durdur"
        footer={
          <>
            <Button variant="secondary" onClick={() => setOpen(false)}>
              Vazgeç
            </Button>
            <Button
              variant="danger"
              disabled={!reason.trim()}
              loading={act.isPending}
              onClick={() => act.mutate({ path: 'stop', body: { reason } }, { onSuccess: () => setOpen(false) })}
            >
              Durdur
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <ErrorBox error={act.error} />
          <Field label="Gerekçe" required>
            {(id) => <Textarea id={id} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} placeholder="Örn. bariyer kaldırılmış, yangın söndürücü yok" />}
          </Field>
        </div>
      </Modal>
    </Section>
  )
}

function RestartAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const first = !permit.workflow.stop?.firstSignerName
  const [correction, setCorrection] = useState('')
  const [photos, setPhotos] = useState<string[]>([])
  const [sig, setSig] = useState<string | null>(null)
  return (
    <Section title={first ? 'Düzeltme ve yeniden başlatma (1. imza)' : 'Yeniden başlatmayı doğrula (2. imza)'}>
      {first ? (
        <Field label="Uygunsuzluk nasıl giderildi?" required>
          {(id) => <Textarea id={id} value={correction} onChange={(e) => setCorrection(e.target.value)} maxLength={1000} />}
        </Field>
      ) : (
        <p className="text-sm">
          Düzeltme: <strong>{permit.workflow.stop?.correction}</strong> ({permit.workflow.stop?.firstSignerName}). Sahada doğrulayıp imzalayın.
        </p>
      )}
      <PhotoPicker value={photos} onChange={setPhotos} min={first ? 1 : 0} label={first ? 'Düzeltme fotoğrafı' : 'Fotoğraf (isteğe bağlı)'} />
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button
        disabled={!sig || (first && (!correction.trim() || photos.length === 0))}
        loading={act.isPending}
        onClick={() => act.mutate({ path: 'restart', body: { correction, photos, signature: sig } })}
      >
        {first ? 'İmzala' : 'İmzala ve yeniden başlat'}
      </Button>
    </Section>
  )
}

function ExtendRequestAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const [end, setEnd] = useState('')
  const [reason, setReason] = useState('')
  const [sig, setSig] = useState<string | null>(null)
  return (
    <Section title="Aynı gün uzatma talebi">
      <p className="text-sm text-muted">
        Bitiş {permit.endTime}. Uzatmayı alan sorumlusu talep eder, vardiya mühendisi ayrıca onaylar. Bitişten sonraki 30 dakika yalnızca uzatma işlemi içindir; bu sürede çalışılmaz.
      </p>
      <div className="grid gap-3 sm:grid-cols-[10rem_1fr]">
        <Field label="Yeni bitiş" required>
          {(id) => <Input id={id} type="time" value={end} onChange={(e) => setEnd(e.target.value)} />}
        </Field>
        <Field label="Gerekçe" required>
          {(id) => <Input id={id} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} />}
        </Field>
      </div>
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button disabled={!end || !reason.trim() || !sig} loading={act.isPending} onClick={() => act.mutate({ path: 'extend', body: { newEndTime: end, reason, signature: sig } })}>
        Uzatma talep et
      </Button>
    </Section>
  )
}

function ExtendConfirmAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const [sig, setSig] = useState<string | null>(null)
  const ext = permit.workflow.pendingExtension!
  return (
    <Section title="Uzatma onayı">
      <p className="text-sm">
        {ext.byName} bitişi <strong>{ext.newEndTime}</strong> saatine uzatmak istiyor. Gerekçe: {ext.reason}
      </p>
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button disabled={!sig} loading={act.isPending} onClick={() => act.mutate({ path: 'extend/confirm', body: { signature: sig } })}>
        Uzatmayı onayla
      </Button>
    </Section>
  )
}

function CloseAction({ permit }: { permit: PermitDetail }) {
  const act = useAction(permit)
  const [photos, setPhotos] = useState<string[]>([])
  const [sig, setSig] = useState<string | null>(null)
  return (
    <Section title={permit.workflow.closeFirstName ? 'Kapanış (2. imza)' : 'İş bitti: kapanış'}>
      <p className="text-sm text-muted">“İş tamamlandı. İşyeri temiz, düzenli ve emniyetli bir şekilde teslim edildi.” Kapanışı işi yapacak yetkili ve alan sorumlusu ayrı ayrı imzalar.</p>
      <PhotoPicker value={photos} onChange={setPhotos} label="Teslim edilen alanın fotoğrafları" />
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button disabled={!sig || photos.length === 0} loading={act.isPending} onClick={() => act.mutate({ path: 'close', body: { photos, signature: sig } })}>
        Kapanışı imzala
      </Button>
    </Section>
  )
}

function PostCheckAction({ permit, minutes }: { permit: PermitDetail; minutes: 60 | 180 }) {
  const act = useAction(permit)
  const [sig, setSig] = useState<string | null>(null)
  const [note, setNote] = useState('')
  return (
    <Section title={minutes === 60 ? 'Yangın kontrolü — iş bitiminden 60 dk sonra' : 'Son kontrol — iş bitiminden 3 saat sonra'}>
      <p className="text-sm text-muted">Çalışma alanını kontrol edin. Alan güvenli ve yangın riski yoksa imzalayın; risk varsa İSG prosedürünü uygulayın.</p>
      <Field label="Not">
        {(id) => <Input id={id} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} placeholder="Yangın gözcüsü adı vb." />}
      </Field>
      <SignaturePad onChange={setSig} />
      <ErrorBox error={act.error} />
      <Button disabled={!sig} loading={act.isPending} onClick={() => act.mutate({ path: 'post-check', body: { minutes, signature: sig, note } })}>
        <AlertOctagon className="size-4" /> Alan güvenli, imzala
      </Button>
    </Section>
  )
}
