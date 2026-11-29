import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createContext, useCallback, useContext, useMemo, type ReactNode } from 'react'
import { api, ApiError } from './api'
import type { Me, Role } from './types'

interface AuthState {
  me: Me | null
  loading: boolean
  /** Oturum bilgisi alınamadı (sunucuya ulaşılamıyor); kullanıcı çıkış yapmış sayılmaz. */
  unreachable: boolean
  retry: () => void
  login: (email: string, password: string) => Promise<Me>
  logout: () => Promise<void>
  setMe: (me: Me) => void
  hasRole: (...roles: Role[]) => boolean
}

const AuthContext = createContext<AuthState | null>(null)

export const ME_KEY = ['auth', 'me'] as const

export function AuthProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient()

  const { data, isPending, error, refetch } = useQuery({
    queryKey: ME_KEY,
    queryFn: async () => {
      try {
        return await api.get<Me>('/api/auth/me')
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) return null
        throw e
      }
    },
    staleTime: 60_000,
    // Sunucu yeniden başlarken (502/503) oturum kapanmış sanılmasın: geçici hatalarda tekrar dene.
    retry: 5,
    retryDelay: (n) => Math.min(1000 * 2 ** n, 8000),
  })

  const setMe = useCallback((me: Me) => qc.setQueryData(ME_KEY, me), [qc])

  /**
   * Oturum değişince önceki kullanıcının verileri önbellekte kalmamalı. qc.clear() kullanılmaz:
   * oturum sorgusunu da silip bu bileşenin gözlemcisini kopuk bırakır ve arayüz eski durumda takılır.
   */
  const switchUser = useCallback(
    (me: Me | null) => {
      qc.setQueryData(ME_KEY, me)
      qc.removeQueries({ predicate: (q) => q.queryKey[0] !== ME_KEY[0] })
    },
    [qc],
  )

  const login = useCallback(
    async (email: string, password: string) => {
      const me = await api.post<Me>('/api/auth/login', { email, password })
      switchUser(me)
      return me
    },
    [switchUser],
  )

  const logout = useCallback(async () => {
    try {
      await api.post('/api/auth/logout')
    } finally {
      switchUser(null)
    }
  }, [switchUser])

  const value = useMemo<AuthState>(
    () => ({
      me: data ?? null,
      loading: isPending,
      unreachable: !!error && data === undefined,
      retry: () => void refetch(),
      login,
      logout,
      setMe,
      hasRole: (...roles) => !!data && roles.some((r) => data.roles.includes(r)),
    }),
    [data, isPending, error, refetch, login, logout, setMe],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth, AuthProvider içinde kullanılmalı')
  return ctx
}
