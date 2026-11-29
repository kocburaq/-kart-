import { Building2, ClipboardList, FileStack, LayoutDashboard, LogOut, Map, Menu, ScrollText, ShieldCheck, UserCog, Users, X } from 'lucide-react'
import { useState, type ComponentType } from 'react'
import { NavLink, Outlet, useNavigate } from 'react-router'
import { useAuth } from '@/lib/auth'
import { initials } from '@/lib/format'
import { ROLE_LABELS, type Role } from '@/lib/types'
import { AlarmBar } from './AlarmBar'
import { cx } from './ui'

interface NavItem {
  to: string
  label: string
  icon: ComponentType<{ className?: string }>
  roles?: Role[]
}

const NAV: { section?: string; items: NavItem[] }[] = [
  {
    items: [
      { to: '/', label: 'Ana sayfa', icon: LayoutDashboard },
      { to: '/izinler', label: 'İş izinleri', icon: ClipboardList },
    ],
  },
  {
    section: 'Firma',
    items: [{ to: '/firmam', label: 'Firma personelim', icon: Users, roles: ['CompanyRep'] }],
  },
  {
    section: 'Yönetim',
    items: [
      { to: '/yonetim/kullanicilar', label: 'Kullanıcılar', icon: UserCog, roles: ['Admin'] },
      {
        to: '/firmalar',
        label: 'Firmalar',
        icon: Building2,
        roles: ['Admin', 'Engineer', 'AreaOwner', 'ShiftEngineer', 'PermitAuthority', 'HseSpecialist', 'Manager', 'SeniorApprover'],
      },
      {
        to: '/sablonlar',
        label: 'Form şablonları',
        icon: FileStack,
        roles: ['Admin', 'Engineer', 'AreaOwner', 'ShiftEngineer', 'PermitAuthority', 'HseSpecialist', 'Manager', 'SeniorApprover'],
      },
      { to: '/yonetim/islem-kaydi', label: 'İşlem kaydı', icon: ScrollText, roles: ['Admin'] },
    ],
  },
]

export function Layout() {
  const { me, logout, hasRole } = useAuth()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  if (!me) return null

  const sections = NAV.map((s) => ({ ...s, items: s.items.filter((i) => !i.roles || hasRole(...i.roles)) })).filter(
    (s) => s.items.length > 0,
  )

  const sidebar = (
    <nav className="flex h-full flex-col" aria-label="Ana menü">
      <div className="flex items-center gap-2.5 px-5 py-5">
        <span className="grid size-9 place-items-center rounded-lg bg-accent text-brand">
          <ShieldCheck className="size-5" aria-hidden />
        </span>
        <div className="leading-tight">
          <p className="font-semibold">İSG İş İzni</p>
          <p className="text-xs text-brand-fg/60">Yerel pilot</p>
        </div>
      </div>

      <div className="flex-1 space-y-5 overflow-y-auto px-3 py-2">
        {sections.map((s, i) => (
          <div key={i}>
            {s.section && <p className="px-3 pb-1.5 text-[11px] font-medium tracking-wider text-brand-fg/50 uppercase">{s.section}</p>}
            <ul className="space-y-0.5">
              {s.items.map((item) => (
                <li key={item.to}>
                  <NavLink
                    to={item.to}
                    end={item.to === '/'}
                    onClick={() => setOpen(false)}
                    className={({ isActive }) =>
                      cx(
                        'flex items-center gap-3 rounded-lg px-3 py-2 text-sm transition',
                        isActive ? 'bg-brand-fg/12 font-medium text-brand-fg' : 'text-brand-fg/75 hover:bg-brand-fg/8 hover:text-brand-fg',
                      )
                    }
                  >
                    <item.icon className="size-4" />
                    {item.label}
                  </NavLink>
                </li>
              ))}
            </ul>
          </div>
        ))}

        <div className="mx-3 rounded-lg border border-dashed border-brand-fg/20 px-3 py-3 text-xs text-brand-fg/60">
          <Map className="mb-1.5 size-4" aria-hidden />
          Saha haritası, denetim ve uygunsuzluk takibi sonraki fazlarda eklenecek.
        </div>
      </div>

      <div className="border-t border-brand-fg/10 p-3">
        <NavLink
          to="/profil"
          onClick={() => setOpen(false)}
          className="flex items-center gap-3 rounded-lg px-2 py-2 hover:bg-brand-fg/8"
        >
          <span className="grid size-9 shrink-0 place-items-center rounded-full bg-accent text-sm font-semibold text-brand">
            {initials(me.fullName)}
          </span>
          <span className="min-w-0 leading-tight">
            <span className="block truncate text-sm font-medium">{me.fullName}</span>
            <span className="block truncate text-xs text-brand-fg/60">{me.roles.map((r) => ROLE_LABELS[r]).join(', ')}</span>
          </span>
        </NavLink>
        <button
          type="button"
          onClick={async () => {
            await logout()
            navigate('/giris', { replace: true })
          }}
          className="mt-1 flex w-full items-center gap-3 rounded-lg px-3 py-2 text-sm text-brand-fg/75 hover:bg-brand-fg/8 hover:text-brand-fg"
        >
          <LogOut className="size-4" />
          Çıkış yap
        </button>
      </div>
    </nav>
  )

  return (
    <div className="min-h-screen lg:pl-64 print:pl-0">
      {/* Masaüstü yan menü */}
      <aside className="fixed inset-y-0 left-0 hidden w-64 print:hidden bg-[#3b2a20] text-[#fbf7f0] [--color-brand-fg:#fbf7f0] [--color-brand:#3b2a20] lg:block">
        {sidebar}
      </aside>

      {/* Mobil üst çubuk */}
      <header className="sticky top-0 z-20 flex items-center justify-between border-b border-border bg-surface/90 px-4 py-3 backdrop-blur lg:hidden print:hidden">
        <button type="button" onClick={() => setOpen(true)} className="rounded-md p-1.5 hover:bg-surface-2" aria-label="Menüyü aç">
          <Menu className="size-5" />
        </button>
        <span className="font-semibold">İSG İş İzni</span>
        <span className="w-8" />
      </header>

      {open && (
        <div className="fixed inset-0 z-30 lg:hidden">
          <div className="absolute inset-0 bg-black/40" onClick={() => setOpen(false)} />
          <aside className="absolute inset-y-0 left-0 w-72 bg-[#3b2a20] text-[#fbf7f0] shadow-xl [--color-brand-fg:#fbf7f0] [--color-brand:#3b2a20]">
            <button
              type="button"
              onClick={() => setOpen(false)}
              className="absolute top-4 right-3 rounded-md p-1.5 text-brand-fg/70 hover:bg-brand-fg/10"
              aria-label="Menüyü kapat"
            >
              <X className="size-5" />
            </button>
            {sidebar}
          </aside>
        </div>
      )}

      <AlarmBar />
      <main className="mx-auto max-w-6xl px-4 py-6 sm:px-6 lg:py-8">
        <Outlet />
      </main>
    </div>
  )
}
