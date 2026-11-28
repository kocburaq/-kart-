import type { UserStatus } from '@/lib/types'

export function statusTone(s: UserStatus): 'ok' | 'warn' | 'danger' | 'neutral' {
  return s === 'Active' ? 'ok' : s === 'Pending' ? 'warn' : s === 'Suspended' ? 'danger' : 'neutral'
}
