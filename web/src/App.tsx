import type { ReactNode } from 'react'
import { BrowserRouter, Link, Navigate, Route, Routes, useLocation } from 'react-router'
import { Layout } from '@/components/Layout'
import { Alert, Spinner } from '@/components/ui'
import { useAuth } from '@/lib/auth'
import type { Role } from '@/lib/types'
import { AuditPage } from '@/pages/AuditPage'
import { ForcedPasswordChangePage, LoginPage, RegisterPage } from '@/pages/AuthPages'
import { CompaniesPage } from '@/pages/CompaniesPage'
import { DashboardPage, MyCompanyPage, ProfilePage } from '@/pages/HomePages'
import { UsersPage } from '@/pages/UsersPage'

const FACTORY: Role[] = ['Admin', 'Engineer', 'AreaOwner', 'ShiftEngineer', 'PermitAuthority', 'HseSpecialist', 'Manager']

function RequireAuth({ children }: { children: ReactNode }) {
  const { me, loading } = useAuth()
  const location = useLocation()
  if (loading) return <Spinner />
  if (!me) return <Navigate to="/giris" replace state={{ from: location.pathname }} />
  if (me.mustChangePassword) return <Navigate to="/sifre-degistir" replace />
  return children
}

function RequireRole({ roles, children }: { roles: Role[]; children: ReactNode }) {
  const { hasRole } = useAuth()
  if (!hasRole(...roles)) return <Alert>Bu sayfayı görüntüleme yetkiniz yok.</Alert>
  return children
}

function NotFound() {
  return (
    <div className="py-16 text-center">
      <p className="text-lg font-semibold">Sayfa bulunamadı</p>
      <Link to="/" className="mt-2 inline-block text-sm text-accent hover:underline">
        Ana sayfaya dön
      </Link>
    </div>
  )
}

export default function App() {
  const { loading } = useAuth()
  if (loading) return <Spinner />

  return (
    <BrowserRouter>
      <Routes>
        <Route path="/giris" element={<LoginPage />} />
        <Route path="/kayit" element={<RegisterPage />} />
        <Route path="/sifre-degistir" element={<ForcedPasswordChangePage />} />
        <Route
          element={
            <RequireAuth>
              <Layout />
            </RequireAuth>
          }
        >
          <Route index element={<DashboardPage />} />
          <Route path="profil" element={<ProfilePage />} />
          <Route
            path="firmam"
            element={
              <RequireRole roles={['CompanyRep']}>
                <MyCompanyPage />
              </RequireRole>
            }
          />
          <Route
            path="firmalar"
            element={
              <RequireRole roles={FACTORY}>
                <CompaniesPage />
              </RequireRole>
            }
          />
          <Route
            path="yonetim/kullanicilar"
            element={
              <RequireRole roles={['Admin']}>
                <UsersPage />
              </RequireRole>
            }
          />
          <Route
            path="yonetim/islem-kaydi"
            element={
              <RequireRole roles={['Admin']}>
                <AuditPage />
              </RequireRole>
            }
          />
          <Route path="*" element={<NotFound />} />
        </Route>
      </Routes>
    </BrowserRouter>
  )
}
