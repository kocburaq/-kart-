import { useQuery } from '@tanstack/react-query'
import { ArrowRight, BellRing, Building2, ClipboardCheck, Map, ShieldAlert, UserCheck, Users } from 'lucide-react'
import type { ComponentType, ReactNode } from 'react'
import { Link } from 'react-router'
import { Alert, Badge, Card, Field, Input, PageHeader, Button, Spinner, Table, Td, Th, EmptyState } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDate } from '@/lib/format'
import {
  PERMIT_STATUS_LABELS,
  ROLE_LABELS,
  STATUS_LABELS,
  permitStatusTone,
  type Company,
  type InboxItem,
  type Me,
  type PermitListItem,
  type Staff,
  type UserListItem,
} from '@/lib/types'
import { ChangePasswordForm } from './AuthPages'
import { useState, type FormEvent } from 'react'
import { statusTone } from './adminShared'

function StatCard({ label, value, to, icon: Icon }: { label: string; value: ReactNode; to?: string; icon: ComponentType<{ className?: string }> }) {
  const body = (
    <Card className="flex items-center gap-4 p-4 transition hover:border-accent">
      <span className="grid size-10 place-items-center rounded-lg bg-accent-soft text-accent">
        <Icon className="size-5" />
      </span>
      <div className="min-w-0 flex-1">
        <p className="text-sm text-muted">{label}</p>
        <p className="text-2xl font-semibold tabular-nums">{value}</p>
      </div>
      {to && <ArrowRight className="size-4 text-muted" />}
    </Card>
  )
  return to ? <Link to={to}>{body}</Link> : body
}

const UPCOMING = [
  { icon: Map, title: 'Saha haritası ve QR', text: 'Hat ve bölge bazlı izin takibi, çakışma uyarısı, QR ile kart açma.' },
  { icon: ShieldAlert, title: 'Denetim ve uygunsuzluk', text: 'İSG denetimi, uygunsuzluk kaydı, firma performansı ve grafikler.' },
]

/** Kullanıcının şu an işlem yapması gereken kartlar: onay bekleyenlere hatırlatma. */
function InboxCard() {
  const inbox = useQuery({ queryKey: ['inbox'], queryFn: () => api.get<InboxItem[]>('/api/inbox'), refetchInterval: 30_000 })
  return (
    <Card className="mb-6">
      <div className="flex items-center justify-between border-b border-border px-5 py-3">
        <h2 className="flex items-center gap-2 font-semibold">
          <BellRing className="size-4 text-accent" /> Sizden beklenenler
        </h2>
        {inbox.data && inbox.data.length > 0 && <Badge tone="accent">{inbox.data.length}</Badge>}
      </div>
      {inbox.isPending ? (
        <Spinner />
      ) : inbox.error ? (
        <div className="p-4">
          <Alert>{errorMessage(inbox.error)}</Alert>
        </div>
      ) : inbox.data.length === 0 ? (
        <p className="px-5 py-6 text-sm text-muted">Şu an sizden beklenen bir işlem yok.</p>
      ) : (
        <ul className="divide-y divide-border">
          {inbox.data.map((i) => (
            <li key={i.permit.id}>
              <Link to={`/izinler/${i.permit.id}`} className="flex flex-wrap items-center gap-3 px-5 py-3 hover:bg-surface-2/60">
                <div className="min-w-0 flex-1">
                  <p className="font-medium">{i.permit.title}</p>
                  <p className="text-sm text-muted">
                    <span className="font-mono text-xs">{i.permit.serialNo}</span> · {i.permit.company.name} · {fmtDate(i.permit.workDate)} {i.permit.startTime}–{i.permit.endTime}
                  </p>
                  <p className="mt-0.5 text-sm text-accent">{i.summary}</p>
                </div>
                <Badge tone={permitStatusTone(i.permit.status)}>{PERMIT_STATUS_LABELS[i.permit.status]}</Badge>
                <ArrowRight className="size-4 text-muted" />
              </Link>
            </li>
          ))}
        </ul>
      )}
    </Card>
  )
}

export function DashboardPage() {
  const { me, hasRole } = useAuth()
  const isAdmin = hasRole('Admin')
  const isFactory = hasRole('Admin', 'Engineer', 'AreaOwner', 'ShiftEngineer', 'PermitAuthority', 'HseSpecialist', 'Manager', 'SeniorApprover')

  const pending = useQuery({
    queryKey: ['admin-users', 'Pending'],
    queryFn: () => api.get<UserListItem[]>('/api/admin/users?status=Pending'),
    enabled: isAdmin,
  })
  const companies = useQuery({ queryKey: ['companies', false], queryFn: () => api.get<Company[]>('/api/companies'), enabled: isFactory })
  const staff = useQuery({ queryKey: ['my-company-staff'], queryFn: () => api.get<Staff[]>('/api/my-company/staff'), enabled: hasRole('CompanyRep') })
  const permits = useQuery({ queryKey: ['permits', ''], queryFn: () => api.get<PermitListItem[]>('/api/permits') })

  if (!me) return null
  const firstName = me.fullName.split(' ')[0]

  return (
    <>
      <PageHeader
        title={`Merhaba, ${firstName}`}
        description={
          <>
            {me.roles.map((r) => ROLE_LABELS[r]).join(' · ')}
            {me.company && <> — {me.company.name}</>}
          </>
        }
      />

      <InboxCard />

      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <StatCard label="İş izinleri" value={permits.data?.length ?? '…'} to="/izinler" icon={ClipboardCheck} />
        {isAdmin && (
          <StatCard label="Onay bekleyen hesap" value={pending.data?.length ?? '…'} to="/yonetim/kullanicilar" icon={UserCheck} />
        )}
        {isFactory && <StatCard label="Aktif yüklenici firma" value={companies.data?.length ?? '…'} to="/firmalar" icon={Building2} />}
        {hasRole('CompanyRep') && (
          <StatCard label="Firma personeli" value={staff.data?.filter((s) => s.status === 'Active').length ?? '…'} to="/firmam" icon={Users} />
        )}
      </div>

      <h2 className="mt-10 mb-3 text-sm font-medium text-muted">Sonraki fazlarda gelecek</h2>
      <div className="grid gap-3 sm:grid-cols-2">
        {UPCOMING.map((u) => (
          <Card key={u.title} className="flex gap-3 p-4">
            <u.icon className="mt-0.5 size-5 shrink-0 text-muted" />
            <div>
              <p className="font-medium">{u.title}</p>
              <p className="mt-0.5 text-sm text-muted">{u.text}</p>
            </div>
          </Card>
        ))}
      </div>
    </>
  )
}

export function ProfilePage() {
  const { me, setMe } = useAuth()
  const [fullName, setFullName] = useState(me?.fullName ?? '')
  const [phone, setPhone] = useState(me?.phone ?? '')
  const [msg, setMsg] = useState<{ tone: 'ok' | 'danger'; text: string } | null>(null)
  const [pwMsg, setPwMsg] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  if (!me) return null

  async function save(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setMsg(null)
    try {
      setMe(await api.put<Me>('/api/auth/profile', { fullName, phone: phone || null }))
      setMsg({ tone: 'ok', text: 'Profil güncellendi.' })
    } catch (err) {
      setMsg({ tone: 'danger', text: errorMessage(err) })
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <PageHeader title="Profil ve güvenlik" />
      <div className="grid gap-6 lg:grid-cols-2">
        <Card className="p-5">
          <h2 className="font-semibold">Bilgilerim</h2>
          <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
            <dt className="text-muted">E-posta</dt>
            <dd>{me.email}</dd>
            <dt className="text-muted">Roller</dt>
            <dd className="flex flex-wrap gap-1">
              {me.roles.map((r) => (
                <Badge key={r} tone="accent">
                  {ROLE_LABELS[r]}
                </Badge>
              ))}
            </dd>
            {me.company && (
              <>
                <dt className="text-muted">Firma</dt>
                <dd>{me.company.name}</dd>
              </>
            )}
          </dl>
          <form onSubmit={save} className="mt-5 space-y-4">
            {msg && <Alert tone={msg.tone}>{msg.text}</Alert>}
            <Field label="Ad soyad" required>
              {(id) => <Input id={id} required value={fullName} onChange={(e) => setFullName(e.target.value)} />}
            </Field>
            <Field label="Telefon">
              {(id) => <Input id={id} type="tel" value={phone} onChange={(e) => setPhone(e.target.value)} />}
            </Field>
            <Button type="submit" variant="secondary" loading={busy}>
              Kaydet
            </Button>
          </form>
        </Card>
        <Card className="p-5">
          <h2 className="font-semibold">Şifre değiştir</h2>
          <p className="mt-1 mb-4 text-sm text-muted">Şifre değiştiğinde diğer cihazlardaki oturumlarınız kapanır.</p>
          {pwMsg && (
            <div className="mb-4">
              <Alert tone="ok">{pwMsg}</Alert>
            </div>
          )}
          <ChangePasswordForm
            onDone={(updated) => {
              setMe(updated)
              setPwMsg('Şifreniz değiştirildi.')
            }}
          />
        </Card>
      </div>
    </>
  )
}

export function MyCompanyPage() {
  const { me } = useAuth()
  const staff = useQuery({ queryKey: ['my-company-staff'], queryFn: () => api.get<Staff[]>('/api/my-company/staff') })

  return (
    <>
      <PageHeader
        title="Firma personelim"
        description={`${me?.company?.name ?? ''} — Yeni çalışanlar kayıt ekranından firmanızı seçerek başvurur; hesaplarını sistem admini onaylar.`}
      />
      <Card>
        {staff.isPending ? (
          <Spinner />
        ) : staff.error ? (
          <div className="p-4">
            <Alert>{errorMessage(staff.error)}</Alert>
          </div>
        ) : staff.data.length === 0 ? (
          <EmptyState title="Kayıtlı personel yok" />
        ) : (
          <StaffTable rows={staff.data} />
        )}
      </Card>
    </>
  )
}

export function StaffTable({ rows }: { rows: Staff[] }) {
  return (
    <Table>
      <thead>
        <tr>
          <Th>Ad soyad</Th>
          <Th>Rol</Th>
          <Th className="hidden sm:table-cell">İletişim</Th>
          <Th>Durum</Th>
        </tr>
      </thead>
      <tbody>
        {rows.map((s) => (
          <tr key={s.id}>
            <Td className="font-medium">{s.fullName}</Td>
            <Td>{s.roles.map((r) => ROLE_LABELS[r]).join(', ') || '—'}</Td>
            <Td className="hidden text-muted sm:table-cell">
              {s.email}
              {s.phone && <div>{s.phone}</div>}
            </Td>
            <Td>
              <Badge tone={statusTone(s.status)}>{STATUS_LABELS[s.status]}</Badge>
            </Td>
          </tr>
        ))}
      </tbody>
    </Table>
  )
}
