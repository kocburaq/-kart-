import { useQuery } from '@tanstack/react-query'
import { ShieldCheck } from 'lucide-react'
import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router'
import { Alert, Button, Card, Field, Input, Select } from '@/components/ui'
import { api, ApiError, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { COMPANY_ROLES, REQUESTABLE_ROLES, ROLE_HINTS, ROLE_LABELS, isCompanyRole, type CompanyRef, type Me, type Role } from '@/lib/types'

function AuthShell({ title, subtitle, children, footer }: { title: string; subtitle?: string; children: ReactNode; footer?: ReactNode }) {
  return (
    <div className="flex min-h-screen items-center justify-center px-4 py-10">
      <div className="w-full max-w-md">
        <div className="mb-6 flex items-center gap-3">
          <span className="grid size-11 place-items-center rounded-xl bg-brand text-brand-fg">
            <ShieldCheck className="size-6" aria-hidden />
          </span>
          <div>
            <p className="text-lg font-semibold leading-tight">İSG İş İzni Platformu</p>
            <p className="text-sm text-muted">Dijital iş izni ve saha güvenliği</p>
          </div>
        </div>
        <Card className="p-6 sm:p-7">
          <h1 className="text-lg font-semibold">{title}</h1>
          {subtitle && <p className="mt-1 text-sm text-muted">{subtitle}</p>}
          <div className="mt-5">{children}</div>
        </Card>
        {footer && <div className="mt-4 text-center text-sm text-muted">{footer}</div>}
      </div>
    </div>
  )
}

export function LoginPage() {
  const { me, login } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<{ message: string; tone: 'danger' | 'warn' } | null>(null)
  const [busy, setBusy] = useState(false)

  if (me) return <Navigate to={me.mustChangePassword ? '/sifre-degistir' : '/'} replace />

  const registered = (location.state as { registered?: boolean } | null)?.registered

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const user = await login(email, password)
      const from = (location.state as { from?: string } | null)?.from
      navigate(user.mustChangePassword ? '/sifre-degistir' : from || '/', { replace: true })
    } catch (err) {
      const pendingLike = err instanceof ApiError && err.code?.startsWith('account_')
      setError({ message: errorMessage(err), tone: pendingLike ? 'warn' : 'danger' })
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      title="Giriş yap"
      subtitle="Hesabınızla giriş yapın."
      footer={
        <>
          Hesabınız yok mu?{' '}
          <Link to="/kayit" className="font-medium text-accent hover:underline">
            Kayıt olun
          </Link>
        </>
      }
    >
      <form onSubmit={submit} className="space-y-4">
        {registered && <Alert tone="ok">Kaydınız alındı. Admin onayından sonra giriş yapabilirsiniz.</Alert>}
        {error && <Alert tone={error.tone}>{error.message}</Alert>}
        <Field label="E-posta">
          {(id) => <Input id={id} type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />}
        </Field>
        <Field label="Şifre">
          {(id) => (
            <Input id={id} type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
          )}
        </Field>
        <Button type="submit" className="w-full" loading={busy}>
          Giriş yap
        </Button>
        <p className="text-xs text-muted">Şifrenizi unuttuysanız sistem adminiyle iletişime geçin; geçici şifre tanımlanır.</p>
      </form>
    </AuthShell>
  )
}

export function RegisterPage() {
  const navigate = useNavigate()
  const [form, setForm] = useState({ fullName: '', email: '', phone: '', password: '', password2: '', role: '' as Role | '', companyId: '' })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const companies = useQuery({ queryKey: ['public-companies'], queryFn: () => api.get<CompanyRef[]>('/api/auth/companies') })
  const needsCompany = form.role !== '' && isCompanyRole(form.role)
  const set = (k: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [k]: e.target.value }))

  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    if (form.password !== form.password2) return setError('Şifreler eşleşmiyor.')
    setBusy(true)
    try {
      await api.post('/api/auth/register', {
        email: form.email,
        fullName: form.fullName,
        phone: form.phone || null,
        password: form.password,
        requestedRole: form.role || null,
        companyId: needsCompany ? form.companyId || null : null,
      })
      navigate('/giris', { replace: true, state: { registered: true } })
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthShell
      title="Kayıt ol"
      subtitle="Talep ettiğiniz rol admin tarafından onaylandıktan sonra hesabınız açılır."
      footer={
        <>
          Zaten hesabınız var mı?{' '}
          <Link to="/giris" className="font-medium text-accent hover:underline">
            Giriş yapın
          </Link>
        </>
      }
    >
      <form onSubmit={submit} className="space-y-4">
        {error && <Alert>{error}</Alert>}
        <Field label="Ad soyad" required>
          {(id) => <Input id={id} required autoComplete="name" value={form.fullName} onChange={set('fullName')} />}
        </Field>
        <Field label="E-posta" required>
          {(id) => <Input id={id} type="email" required autoComplete="email" value={form.email} onChange={set('email')} />}
        </Field>
        <Field label="Telefon">
          {(id) => <Input id={id} type="tel" autoComplete="tel" value={form.phone} onChange={set('phone')} />}
        </Field>
        <Field label="Talep edilen rol" required hint={form.role ? ROLE_HINTS[form.role] : undefined}>
          {(id) => (
            <Select id={id} required value={form.role} onChange={set('role')}>
              <option value="">Seçin…</option>
              <optgroup label="Yüklenici firma">
                {COMPANY_ROLES.map((r) => (
                  <option key={r} value={r}>
                    {ROLE_LABELS[r]}
                  </option>
                ))}
              </optgroup>
              <optgroup label="Fabrika personeli">
                {REQUESTABLE_ROLES.filter((r) => !isCompanyRole(r)).map((r) => (
                  <option key={r} value={r}>
                    {ROLE_LABELS[r]}
                  </option>
                ))}
              </optgroup>
            </Select>
          )}
        </Field>
        {needsCompany && (
          <Field label="Firma" required hint="Listede firmanız yoksa sistem adminine bildirin.">
            {(id) => (
              <Select id={id} required value={form.companyId} onChange={set('companyId')}>
                <option value="">{companies.isPending ? 'Yükleniyor…' : 'Seçin…'}</option>
                {companies.data?.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </Select>
            )}
          </Field>
        )}
        <Field label="Şifre" required hint="En az 10 karakter; harf ve rakam içermeli.">
          {(id) => <Input id={id} type="password" required minLength={10} autoComplete="new-password" value={form.password} onChange={set('password')} />}
        </Field>
        <Field label="Şifre (tekrar)" required>
          {(id) => <Input id={id} type="password" required autoComplete="new-password" value={form.password2} onChange={set('password2')} />}
        </Field>
        <Button type="submit" className="w-full" loading={busy}>
          Kayıt talebi gönder
        </Button>
      </form>
    </AuthShell>
  )
}

export function ChangePasswordForm({ onDone }: { onDone: (me: Me) => void }) {
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [next2, setNext2] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    if (next !== next2) return setError('Yeni şifreler eşleşmiyor.')
    setBusy(true)
    try {
      onDone(await api.post<Me>('/api/auth/change-password', { currentPassword: current, newPassword: next }))
      setCurrent('')
      setNext('')
      setNext2('')
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form onSubmit={submit} className="space-y-4">
      {error && <Alert>{error}</Alert>}
      <Field label="Mevcut şifre" required>
        {(id) => <Input id={id} type="password" required autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />}
      </Field>
      <Field label="Yeni şifre" required hint="En az 10 karakter; harf ve rakam içermeli.">
        {(id) => <Input id={id} type="password" required minLength={10} autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />}
      </Field>
      <Field label="Yeni şifre (tekrar)" required>
        {(id) => <Input id={id} type="password" required autoComplete="new-password" value={next2} onChange={(e) => setNext2(e.target.value)} />}
      </Field>
      <Button type="submit" loading={busy}>
        Şifreyi değiştir
      </Button>
    </form>
  )
}

export function ForcedPasswordChangePage() {
  const { me, setMe, logout } = useAuth()
  const navigate = useNavigate()
  if (!me) return <Navigate to="/giris" replace />
  if (!me.mustChangePassword) return <Navigate to="/" replace />

  return (
    <AuthShell
      title="Yeni şifre belirleyin"
      subtitle="Hesabınız geçici şifreyle açıldı. Devam etmek için kendi şifrenizi belirleyin."
      footer={
        <button type="button" className="hover:underline" onClick={() => logout().then(() => navigate('/giris'))}>
          Çıkış yap
        </button>
      }
    >
      <ChangePasswordForm
        onDone={(updated) => {
          setMe(updated)
          navigate('/', { replace: true })
        }}
      />
    </AuthShell>
  )
}
