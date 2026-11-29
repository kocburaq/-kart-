import { useMutation, useQuery } from '@tanstack/react-query'
import { Plus, Search } from 'lucide-react'
import { useMemo, useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { Alert, Badge, Button, Card, EmptyState, Field, Input, Modal, PageHeader, Select, Spinner, Table, Td, Th } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDate, fmtDateTime } from '@/lib/format'
import { PERMIT_STATUS_LABELS, type Company, type PermitDetail, type PermitListItem, type PermitStatus } from '@/lib/types'

export function permitStatusTone(s: PermitStatus): 'neutral' | 'info' | 'danger' {
  return s === 'Draft' ? 'neutral' : s === 'Submitted' ? 'info' : 'danger'
}

/** Fabrikanın yerel tarihi (UTC+3) — tarayıcı saat diliminden bağımsız. */
export function factoryToday(offsetDays = 0) {
  const d = new Date(Date.now() + 3 * 3600_000 + offsetDays * 86400_000)
  return d.toISOString().slice(0, 10)
}

export function PermitsPage() {
  const { hasRole } = useAuth()
  const canCreate = hasRole('CompanyRep', 'Admin')
  const [status, setStatus] = useState<PermitStatus | ''>('')
  const [q, setQ] = useState('')
  const [creating, setCreating] = useState(false)

  const permits = useQuery({
    queryKey: ['permits', status],
    queryFn: () => api.get<PermitListItem[]>(`/api/permits${status ? `?status=${status}` : ''}`),
  })

  const rows = useMemo(() => {
    const term = q.trim().toLocaleLowerCase('tr-TR')
    return (permits.data ?? []).filter(
      (p) => !term || p.title.toLocaleLowerCase('tr-TR').includes(term) || p.serialNo.includes(term) || p.company.name.toLocaleLowerCase('tr-TR').includes(term),
    )
  }, [permits.data, q])

  return (
    <>
      <PageHeader
        title="İş izinleri"
        description="Ana iş izin formu ve ona bağlı ek izinlerden oluşan iş kartları."
        actions={
          canCreate && (
            <Button onClick={() => setCreating(true)}>
              <Plus className="size-4" /> Yeni iş kartı
            </Button>
          )
        }
      />

      <div className="mb-4 flex flex-wrap gap-2">
        <div className="relative min-w-56 flex-1 sm:flex-none">
          <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" />
          <Input placeholder="Seri no, başlık veya firma" className="pl-9" value={q} onChange={(e) => setQ(e.target.value)} aria-label="Ara" />
        </div>
        <div className="w-48">
          <Select value={status} onChange={(e) => setStatus(e.target.value as PermitStatus | '')} aria-label="Durum">
            <option value="">Tüm durumlar</option>
            {Object.entries(PERMIT_STATUS_LABELS).map(([k, v]) => (
              <option key={k} value={k}>
                {v}
              </option>
            ))}
          </Select>
        </div>
      </div>

      <Card>
        {permits.isPending ? (
          <Spinner />
        ) : permits.error ? (
          <div className="p-4">
            <Alert>{errorMessage(permits.error)}</Alert>
          </div>
        ) : rows.length === 0 ? (
          <EmptyState title="İş kartı yok">{canCreate ? 'Yeni bir iş kartı açarak başlayın.' : 'Size görünen bir iş kartı bulunmuyor.'}</EmptyState>
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Kart</Th>
                <Th className="hidden md:table-cell">Firma</Th>
                <Th>Çalışma</Th>
                <Th className="hidden sm:table-cell">Formlar</Th>
                <Th>Durum</Th>
              </tr>
            </thead>
            <tbody>
              {rows.map((p) => (
                <tr key={p.id} className="hover:bg-surface-2/60">
                  <Td>
                    <Link to={`/izinler/${p.id}`} className="font-medium hover:text-accent hover:underline">
                      {p.title}
                    </Link>
                    <div className="font-mono text-xs text-muted">{p.serialNo}</div>
                  </Td>
                  <Td className="hidden md:table-cell">{p.company.name}</Td>
                  <Td className="whitespace-nowrap">
                    {fmtDate(p.workDate)}
                    <div className="text-xs text-muted">
                      {p.startTime}–{p.endTime} · {p.memberCount} kişi
                    </div>
                  </Td>
                  <Td className="hidden sm:table-cell">
                    <div className="flex flex-wrap gap-1">
                      {p.forms.map((f) => (
                        <Badge key={f} tone={f === 'ANA' ? 'accent' : 'neutral'}>
                          {f}
                        </Badge>
                      ))}
                    </div>
                  </Td>
                  <Td>
                    <Badge tone={permitStatusTone(p.status)}>{PERMIT_STATUS_LABELS[p.status]}</Badge>
                    <div className="mt-1 text-xs text-muted">{fmtDateTime(p.updatedAt)}</div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {creating && <CreatePermitDialog onClose={() => setCreating(false)} />}
    </>
  )
}

function CreatePermitDialog({ onClose }: { onClose: () => void }) {
  const { hasRole, me } = useAuth()
  const navigate = useNavigate()
  const isAdmin = hasRole('Admin')
  const [form, setForm] = useState({ companyId: '', title: '', workDate: factoryToday(), startTime: '08:00', endTime: '17:00' })
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [k]: e.target.value }))

  const companies = useQuery({ queryKey: ['companies', false], queryFn: () => api.get<Company[]>('/api/companies'), enabled: isAdmin })
  const create = useMutation({
    mutationFn: () => api.post<PermitDetail>('/api/permits', { ...form, companyId: isAdmin ? form.companyId || null : null }),
    onSuccess: (p) => navigate(`/izinler/${p.id}`),
  })

  return (
    <Modal
      open
      onClose={onClose}
      title="Yeni iş kartı"
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button loading={create.isPending} onClick={() => create.mutate()}>
            Kartı oluştur
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        {create.error && <Alert>{errorMessage(create.error)}</Alert>}
        {isAdmin ? (
          <Field label="Firma" required hint="Admin, kartı seçilen firma adına açar. Kart yine mühendis kontrolünden geçer.">
            {(id) => (
              <Select id={id} value={form.companyId} onChange={set('companyId')}>
                <option value="">Seçin…</option>
                {companies.data?.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </Select>
            )}
          </Field>
        ) : (
          <p className="text-sm text-muted">
            Firma: <strong className="text-text">{me?.company?.name}</strong>
          </p>
        )}
        <Field label="Kısa başlık" required hint="Listede kartı tanıtır, ör. “2. hat dolum makinesi rulman değişimi”.">
          {(id) => <Input id={id} value={form.title} onChange={set('title')} maxLength={200} />}
        </Field>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="Tarih" required>
            {(id) => <Input id={id} type="date" value={form.workDate} min={factoryToday()} max={factoryToday(90)} onChange={set('workDate')} />}
          </Field>
          <Field label="Başlangıç" required>
            {(id) => <Input id={id} type="time" value={form.startTime} onChange={set('startTime')} />}
          </Field>
          <Field label="Bitiş" required>
            {(id) => <Input id={id} type="time" value={form.endTime} onChange={set('endTime')} />}
          </Field>
        </div>
        <p className="text-xs text-muted">İzin günlüktür; aynı gün içinde kapanır. En fazla 90 gün sonrası için taslak açılabilir.</p>
      </div>
    </Modal>
  )
}
