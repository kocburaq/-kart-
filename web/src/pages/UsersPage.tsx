import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Copy, KeyRound, Plus, Search } from 'lucide-react'
import { useMemo, useState } from 'react'
import { Alert, Badge, Button, Card, EmptyState, Field, Input, Modal, PageHeader, Select, Spinner, Table, Td, Textarea, Th, cx } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDateTime } from '@/lib/format'
import {
  COMPANY_ROLES,
  FACTORY_ROLES,
  ROLE_HINTS,
  ROLE_LABELS,
  STATUS_LABELS,
  isCompanyRole,
  type Company,
  type Role,
  type TemporaryPassword,
  type UserListItem,
  type UserStatus,
} from '@/lib/types'
import { statusTone } from './adminShared'

type Dialog =
  | { kind: 'approve'; user: UserListItem }
  | { kind: 'roles'; user: UserListItem }
  | { kind: 'reject'; user: UserListItem }
  | { kind: 'suspend'; user: UserListItem }
  | { kind: 'reset'; user: UserListItem }
  | { kind: 'create' }
  | { kind: 'temp'; email: string; password: string }

export function UsersPage() {
  const qc = useQueryClient()
  const { me } = useAuth()
  const [tab, setTab] = useState<'pending' | 'all'>('pending')
  const [q, setQ] = useState('')
  const [status, setStatus] = useState<UserStatus | ''>('')
  const [dialog, setDialog] = useState<Dialog | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  const users = useQuery({ queryKey: ['admin-users', 'all'], queryFn: () => api.get<UserListItem[]>('/api/admin/users') })
  const companies = useQuery({ queryKey: ['companies', false], queryFn: () => api.get<Company[]>('/api/companies') })

  const pending = useMemo(() => users.data?.filter((u) => u.status === 'Pending') ?? [], [users.data])
  const filtered = useMemo(() => {
    const term = q.trim().toLocaleLowerCase('tr-TR')
    return (users.data ?? []).filter(
      (u) =>
        (!status || u.status === status) &&
        (!term || u.fullName.toLocaleLowerCase('tr-TR').includes(term) || u.email.includes(term) || u.company?.name.toLocaleLowerCase('tr-TR').includes(term)),
    )
  }, [users.data, q, status])

  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-users'] })
  const done = (text: string) => {
    setDialog(null)
    setNotice(text)
    refresh()
  }

  const reactivate = useMutation({
    mutationFn: (u: UserListItem) => api.post(`/api/admin/users/${u.id}/reactivate`),
    onSuccess: (_, u) => done(`${u.fullName} yeniden etkinleştirildi.`),
    onError: (e) => setNotice(errorMessage(e)),
  })

  const rows = tab === 'pending' ? pending : filtered

  return (
    <>
      <PageHeader
        title="Kullanıcılar"
        description="Kayıt taleplerini onaylayın, rolleri ve hesap durumlarını yönetin. Tüm işlemler kayıt altına alınır."
        actions={
          <Button onClick={() => setDialog({ kind: 'create' })}>
            <Plus className="size-4" /> Kullanıcı ekle
          </Button>
        }
      />

      {notice && (
        <div className="mb-4">
          <Alert tone="info">{notice}</Alert>
        </div>
      )}

      <div className="mb-4 flex flex-wrap items-center gap-2">
        <div className="inline-flex rounded-lg border border-border bg-surface p-1" role="tablist">
          {(
            [
              ['pending', `Onay bekleyen (${pending.length})`],
              ['all', 'Tüm kullanıcılar'],
            ] as const
          ).map(([key, label]) => (
            <button
              key={key}
              role="tab"
              aria-selected={tab === key}
              onClick={() => setTab(key)}
              className={cx('rounded-md px-3 py-1.5 text-sm', tab === key ? 'bg-brand text-brand-fg' : 'text-muted hover:text-text')}
            >
              {label}
            </button>
          ))}
        </div>
        {tab === 'all' && (
          <>
            <div className="relative min-w-56 flex-1 sm:flex-none">
              <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted" />
              <Input placeholder="Ad, e-posta veya firma ara" className="pl-9" value={q} onChange={(e) => setQ(e.target.value)} aria-label="Ara" />
            </div>
            <div className="w-40">
              <Select value={status} onChange={(e) => setStatus(e.target.value as UserStatus | '')} aria-label="Durum">
                <option value="">Tüm durumlar</option>
                {Object.entries(STATUS_LABELS).map(([k, v]) => (
                  <option key={k} value={k}>
                    {v}
                  </option>
                ))}
              </Select>
            </div>
          </>
        )}
      </div>

      <Card>
        {users.isPending ? (
          <Spinner />
        ) : users.error ? (
          <div className="p-4">
            <Alert>{errorMessage(users.error)}</Alert>
          </div>
        ) : rows.length === 0 ? (
          <EmptyState title={tab === 'pending' ? 'Onay bekleyen kayıt yok' : 'Kullanıcı bulunamadı'} />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Kullanıcı</Th>
                <Th>{tab === 'pending' ? 'Talep' : 'Roller'}</Th>
                <Th className="hidden md:table-cell">{tab === 'pending' ? 'Kayıt' : 'Son giriş'}</Th>
                <Th>Durum</Th>
                <Th className="text-right">İşlem</Th>
              </tr>
            </thead>
            <tbody>
              {rows.map((u) => (
                <tr key={u.id}>
                  <Td>
                    <div className="font-medium">{u.fullName}</div>
                    <div className="text-xs text-muted">{u.email}</div>
                    {u.phone && <div className="text-xs text-muted">{u.phone}</div>}
                  </Td>
                  <Td>
                    {u.status === 'Pending' ? (
                      <>
                        <div>{u.requestedRole ? ROLE_LABELS[u.requestedRole] : '—'}</div>
                        {u.requestedCompany && <div className="text-xs text-muted">{u.requestedCompany.name}</div>}
                      </>
                    ) : (
                      <>
                        <div className="flex flex-wrap gap-1">
                          {u.roles.length === 0 && <span className="text-muted">—</span>}
                          {u.roles.map((r) => (
                            <Badge key={r} tone={r === 'Admin' ? 'accent' : 'neutral'}>
                              {ROLE_LABELS[r]}
                            </Badge>
                          ))}
                        </div>
                        {u.company && <div className="mt-1 text-xs text-muted">{u.company.name}</div>}
                      </>
                    )}
                  </Td>
                  <Td className="hidden text-muted md:table-cell">{fmtDateTime(u.status === 'Pending' ? u.createdAt : u.lastLoginAt)}</Td>
                  <Td>
                    <Badge tone={statusTone(u.status)}>{STATUS_LABELS[u.status]}</Badge>
                    {u.statusReason && <div className="mt-1 max-w-48 text-xs text-muted">{u.statusReason}</div>}
                  </Td>
                  <Td className="text-right">
                    <div className="flex flex-wrap justify-end gap-1.5 lg:flex-nowrap">
                      {u.status === 'Pending' && (
                        <>
                          <Button size="sm" onClick={() => setDialog({ kind: 'approve', user: u })}>
                            Onayla
                          </Button>
                          <Button size="sm" variant="secondary" onClick={() => setDialog({ kind: 'reject', user: u })}>
                            Reddet
                          </Button>
                        </>
                      )}
                      {(u.status === 'Active' || u.status === 'Suspended') && (
                        <>
                          <Button size="sm" variant="secondary" onClick={() => setDialog({ kind: 'roles', user: u })}>
                            Roller
                          </Button>
                          <Button size="sm" variant="ghost" onClick={() => setDialog({ kind: 'reset', user: u })} title="Geçici şifre ver">
                            <KeyRound className="size-4" />
                            <span className="sr-only">Şifre sıfırla</span>
                          </Button>
                        </>
                      )}
                      {u.status === 'Active' && u.id !== me?.id && (
                        <Button size="sm" variant="ghost" className="text-danger" onClick={() => setDialog({ kind: 'suspend', user: u })}>
                          Askıya al
                        </Button>
                      )}
                      {u.status === 'Suspended' && (
                        <Button size="sm" variant="secondary" loading={reactivate.isPending} onClick={() => reactivate.mutate(u)}>
                          Etkinleştir
                        </Button>
                      )}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {(dialog?.kind === 'approve' || dialog?.kind === 'roles') && (
        <RolesDialog
          user={dialog.user}
          mode={dialog.kind}
          companies={companies.data ?? []}
          onClose={() => setDialog(null)}
          onDone={(text) => done(text)}
        />
      )}
      {(dialog?.kind === 'reject' || dialog?.kind === 'suspend') && (
        <ReasonDialog user={dialog.user} mode={dialog.kind} onClose={() => setDialog(null)} onDone={done} />
      )}
      {dialog?.kind === 'reset' && (
        <ResetDialog
          user={dialog.user}
          onClose={() => setDialog(null)}
          onDone={(password) => {
            refresh()
            setDialog({ kind: 'temp', email: dialog.user.email, password })
          }}
        />
      )}
      {dialog?.kind === 'create' && (
        <CreateDialog
          companies={companies.data ?? []}
          onClose={() => setDialog(null)}
          onDone={(email, password) => {
            refresh()
            setDialog({ kind: 'temp', email, password })
          }}
        />
      )}
      {dialog?.kind === 'temp' && <TempPasswordDialog email={dialog.email} password={dialog.password} onClose={() => setDialog(null)} />}
    </>
  )
}

/** Yüklenici ve fabrika rolleri aynı hesapta birleşemez; bir gruptan seçim diğerini temizler. */
function RoleEditor({
  roles,
  companyId,
  companies,
  onChange,
}: {
  roles: Role[]
  companyId: string
  companies: Company[]
  onChange: (roles: Role[], companyId: string) => void
}) {
  const companyMode = roles.some(isCompanyRole)

  function toggle(r: Role) {
    if (roles.includes(r)) return onChange(roles.filter((x) => x !== r), companyId)
    const sameGroup = roles.filter((x) => isCompanyRole(x) === isCompanyRole(r))
    onChange([...sameGroup, r], isCompanyRole(r) ? companyId : '')
  }

  const group = (title: string, list: Role[]) => (
    <fieldset className="space-y-1.5">
      <legend className="mb-1.5 text-sm font-medium">{title}</legend>
      {list.map((r) => (
        <label key={r} className="flex cursor-pointer gap-2.5 rounded-lg border border-border px-3 py-2 hover:bg-surface-2">
          <input type="checkbox" className="mt-0.5 accent-[var(--color-accent)]" checked={roles.includes(r)} onChange={() => toggle(r)} />
          <span>
            <span className="block text-sm">{ROLE_LABELS[r]}</span>
            <span className="block text-xs text-muted">{ROLE_HINTS[r]}</span>
          </span>
        </label>
      ))}
    </fieldset>
  )

  return (
    <div className="space-y-4">
      <div className="grid gap-4 sm:grid-cols-2">
        {group('Fabrika personeli', FACTORY_ROLES)}
        <div className="space-y-4">
          {group('Yüklenici firma', COMPANY_ROLES)}
          {companyMode && (
            <Field label="Firma" required>
              {(id) => (
                <Select id={id} value={companyId} onChange={(e) => onChange(roles, e.target.value)}>
                  <option value="">Seçin…</option>
                  {companies.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
                </Select>
              )}
            </Field>
          )}
        </div>
      </div>
      <p className="text-xs text-muted">Yüklenici rolleri fabrika rolleriyle aynı hesapta birleştirilemez. Rol değişikliği kullanıcının açık oturumlarını kapatır.</p>
    </div>
  )
}

function RolesDialog({
  user,
  mode,
  companies,
  onClose,
  onDone,
}: {
  user: UserListItem
  mode: 'approve' | 'roles'
  companies: Company[]
  onClose: () => void
  onDone: (text: string) => void
}) {
  const initialRoles = mode === 'approve' ? (user.requestedRole ? [user.requestedRole] : []) : user.roles
  const initialCompany = mode === 'approve' ? (user.requestedCompany?.id ?? '') : (user.company?.id ?? '')
  const [roles, setRoles] = useState<Role[]>(initialRoles)
  const [companyId, setCompanyId] = useState(initialCompany)

  const save = useMutation({
    mutationFn: () => {
      const body = { roles, companyId: companyId || null }
      return mode === 'approve' ? api.post(`/api/admin/users/${user.id}/approve`, body) : api.put(`/api/admin/users/${user.id}/roles`, body)
    },
    onSuccess: () => onDone(mode === 'approve' ? `${user.fullName} onaylandı; artık giriş yapabilir.` : `${user.fullName} için roller güncellendi.`),
  })

  return (
    <Modal
      open
      wide
      onClose={onClose}
      title={mode === 'approve' ? `Hesabı onayla — ${user.fullName}` : `Rolleri düzenle — ${user.fullName}`}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button loading={save.isPending} disabled={roles.length === 0} onClick={() => save.mutate()}>
            {mode === 'approve' ? 'Onayla ve hesabı aç' : 'Kaydet'}
          </Button>
        </>
      }
    >
      {mode === 'approve' && (
        <p className="mb-4 text-sm text-muted">
          Talep edilen rol: <strong className="text-text">{user.requestedRole ? ROLE_LABELS[user.requestedRole] : '—'}</strong>
          {user.requestedCompany && <> ({user.requestedCompany.name})</>}. Gerekirse değiştirebilirsiniz.
        </p>
      )}
      {save.error && (
        <div className="mb-4">
          <Alert>{errorMessage(save.error)}</Alert>
        </div>
      )}
      <RoleEditor
        roles={roles}
        companyId={companyId}
        companies={companies}
        onChange={(r, c) => {
          setRoles(r)
          setCompanyId(c)
        }}
      />
    </Modal>
  )
}

function ReasonDialog({ user, mode, onClose, onDone }: { user: UserListItem; mode: 'reject' | 'suspend'; onClose: () => void; onDone: (t: string) => void }) {
  const [reason, setReason] = useState('')
  const save = useMutation({
    mutationFn: () => api.post(`/api/admin/users/${user.id}/${mode}`, { reason }),
    onSuccess: () => onDone(mode === 'reject' ? `${user.fullName} kaydı reddedildi.` : `${user.fullName} askıya alındı; açık oturumları kapatıldı.`),
  })
  return (
    <Modal
      open
      onClose={onClose}
      title={mode === 'reject' ? 'Kaydı reddet' : 'Hesabı askıya al'}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button variant="danger" loading={save.isPending} disabled={!reason.trim()} onClick={() => save.mutate()}>
            {mode === 'reject' ? 'Reddet' : 'Askıya al'}
          </Button>
        </>
      }
    >
      <p className="mb-4 text-sm">
        <strong>{user.fullName}</strong> ({user.email})
      </p>
      {save.error && (
        <div className="mb-4">
          <Alert>{errorMessage(save.error)}</Alert>
        </div>
      )}
      <Field label="Gerekçe" required hint="Kullanıcı giriş yapmaya çalıştığında bu gerekçeyi görür.">
        {(id) => <Textarea id={id} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} />}
      </Field>
    </Modal>
  )
}

function ResetDialog({ user, onClose, onDone }: { user: UserListItem; onClose: () => void; onDone: (password: string) => void }) {
  const save = useMutation({
    mutationFn: () => api.post<TemporaryPassword>(`/api/admin/users/${user.id}/reset-password`),
    onSuccess: (r) => onDone(r.temporaryPassword),
  })
  return (
    <Modal
      open
      onClose={onClose}
      title="Geçici şifre ver"
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button loading={save.isPending} onClick={() => save.mutate()}>
            Geçici şifre oluştur
          </Button>
        </>
      }
    >
      {save.error && (
        <div className="mb-4">
          <Alert>{errorMessage(save.error)}</Alert>
        </div>
      )}
      <p className="text-sm">
        <strong>{user.fullName}</strong> için yeni bir geçici şifre oluşturulacak. Mevcut şifresi ve açık oturumları geçersiz olur; ilk girişte kendi şifresini
        belirlemesi gerekir.
      </p>
    </Modal>
  )
}

function CreateDialog({ companies, onClose, onDone }: { companies: Company[]; onClose: () => void; onDone: (email: string, password: string) => void }) {
  const [form, setForm] = useState({ fullName: '', email: '', phone: '' })
  const [roles, setRoles] = useState<Role[]>([])
  const [companyId, setCompanyId] = useState('')
  const save = useMutation({
    mutationFn: () =>
      api.post<TemporaryPassword>('/api/admin/users', { ...form, phone: form.phone || null, roles, companyId: companyId || null }),
    onSuccess: (r) => onDone(form.email.trim().toLowerCase(), r.temporaryPassword),
  })
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [k]: e.target.value }))

  return (
    <Modal
      open
      wide
      onClose={onClose}
      title="Kullanıcı ekle"
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button loading={save.isPending} disabled={roles.length === 0} onClick={() => save.mutate()}>
            Hesabı oluştur
          </Button>
        </>
      }
    >
      {save.error && (
        <div className="mb-4">
          <Alert>{errorMessage(save.error)}</Alert>
        </div>
      )}
      <div className="mb-5 grid gap-4 sm:grid-cols-3">
        <Field label="Ad soyad" required>
          {(id) => <Input id={id} value={form.fullName} onChange={set('fullName')} />}
        </Field>
        <Field label="E-posta" required>
          {(id) => <Input id={id} type="email" value={form.email} onChange={set('email')} />}
        </Field>
        <Field label="Telefon">
          {(id) => <Input id={id} type="tel" value={form.phone} onChange={set('phone')} />}
        </Field>
      </div>
      <RoleEditor
        roles={roles}
        companyId={companyId}
        companies={companies}
        onChange={(r, c) => {
          setRoles(r)
          setCompanyId(c)
        }}
      />
    </Modal>
  )
}

function TempPasswordDialog({ email, password, onClose }: { email: string; password: string; onClose: () => void }) {
  const [copied, setCopied] = useState(false)
  return (
    <Modal open onClose={onClose} title="Geçici şifre" footer={<Button onClick={onClose}>Tamam</Button>}>
      <Alert tone="warn">Bu şifre yalnızca şimdi gösterilir. Kullanıcıya güvenli bir yoldan iletin; ilk girişte değiştirmesi istenecek.</Alert>
      <dl className="mt-4 space-y-3 text-sm">
        <div>
          <dt className="text-muted">E-posta</dt>
          <dd className="font-medium">{email}</dd>
        </div>
        <div>
          <dt className="text-muted">Geçici şifre</dt>
          <dd className="mt-1 flex items-center gap-2">
            <code className="rounded-md bg-surface-2 px-3 py-2 font-mono text-base tracking-wider">{password}</code>
            <Button
              size="sm"
              variant="secondary"
              onClick={async () => {
                await navigator.clipboard.writeText(password)
                setCopied(true)
              }}
            >
              <Copy className="size-4" /> {copied ? 'Kopyalandı' : 'Kopyala'}
            </Button>
          </dd>
        </div>
      </dl>
    </Modal>
  )
}
