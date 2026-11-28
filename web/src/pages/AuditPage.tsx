import { useQuery } from '@tanstack/react-query'
import { Alert, Card, EmptyState, PageHeader, Spinner, Table, Td, Th } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { fmtDateTime } from '@/lib/format'
import type { AuditRow } from '@/lib/types'

const ACTIONS: Record<string, string> = {
  'system.admin_seeded': 'İlk admin oluşturuldu',
  'user.registered': 'Kayıt talebi',
  'user.login': 'Giriş',
  'user.locked_out': 'Hesap geçici kilitlendi',
  'user.approved': 'Hesap onaylandı',
  'user.rejected': 'Kayıt reddedildi',
  'user.suspended': 'Hesap askıya alındı',
  'user.reactivated': 'Hesap etkinleştirildi',
  'user.roles_changed': 'Roller değişti',
  'user.password_reset': 'Geçici şifre verildi',
  'user.password_changed': 'Şifre değiştirildi',
  'user.profile_updated': 'Profil güncellendi',
  'user.created_by_admin': 'Admin hesap açtı',
  'company.created': 'Firma eklendi',
  'company.updated': 'Firma güncellendi',
}

export function AuditPage() {
  const rows = useQuery({ queryKey: ['audit'], queryFn: () => api.get<AuditRow[]>('/api/admin/audit?take=300') })

  return (
    <>
      <PageHeader title="İşlem kaydı" description="Son 300 işlem. Kayıtlar değiştirilemez ve silinemez." />
      <Card>
        {rows.isPending ? (
          <Spinner />
        ) : rows.error ? (
          <div className="p-4">
            <Alert>{errorMessage(rows.error)}</Alert>
          </div>
        ) : rows.data.length === 0 ? (
          <EmptyState title="Kayıt yok" />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Zaman</Th>
                <Th>İşlem</Th>
                <Th>Yapan</Th>
                <Th className="hidden lg:table-cell">Ayrıntı</Th>
              </tr>
            </thead>
            <tbody>
              {rows.data.map((r) => (
                <tr key={r.id}>
                  <Td className="whitespace-nowrap text-muted">{fmtDateTime(r.at)}</Td>
                  <Td>
                    {ACTIONS[r.action] ?? r.action}
                    <div className="font-mono text-[11px] text-muted">
                      {r.entityType}:{r.entityId.slice(0, 8)}
                    </div>
                  </Td>
                  <Td>{r.actorName ?? <span className="text-muted">Sistem</span>}</Td>
                  <Td className="hidden lg:table-cell">
                    {r.details && (
                      <code className="line-clamp-2 max-w-sm font-mono text-xs break-all text-muted" title={r.details}>
                        {r.details}
                      </code>
                    )}
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>
    </>
  )
}
