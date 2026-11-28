import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Users } from 'lucide-react'
import { useState } from 'react'
import { Alert, Badge, Button, Card, EmptyState, Field, Input, Modal, PageHeader, Spinner, Table, Td, Th } from '@/components/ui'
import { api, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDate } from '@/lib/format'
import type { Company, Staff } from '@/lib/types'
import { StaffTable } from './HomePages'

export function CompaniesPage() {
  const qc = useQueryClient()
  const { hasRole } = useAuth()
  const isAdmin = hasRole('Admin')
  const [showInactive, setShowInactive] = useState(false)
  const [editing, setEditing] = useState<Company | 'new' | null>(null)
  const [staffOf, setStaffOf] = useState<Company | null>(null)

  const companies = useQuery({
    queryKey: ['companies', showInactive],
    queryFn: () => api.get<Company[]>(`/api/companies${showInactive ? '?includeInactive=true' : ''}`),
  })

  return (
    <>
      <PageHeader
        title="Yüklenici firmalar"
        description="Fabrikada çalışan yüklenici firmalar ve personeli."
        actions={
          isAdmin && (
            <Button onClick={() => setEditing('new')}>
              <Plus className="size-4" /> Firma ekle
            </Button>
          )
        }
      />

      <label className="mb-3 inline-flex items-center gap-2 text-sm text-muted">
        <input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} className="accent-[var(--color-accent)]" />
        Pasif firmaları da göster
      </label>

      <Card>
        {companies.isPending ? (
          <Spinner />
        ) : companies.error ? (
          <div className="p-4">
            <Alert>{errorMessage(companies.error)}</Alert>
          </div>
        ) : companies.data.length === 0 ? (
          <EmptyState title="Kayıtlı firma yok">{isAdmin && 'Yeni firma eklemek için “Firma ekle”yi kullanın.'}</EmptyState>
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Firma</Th>
                <Th className="hidden sm:table-cell">Yetkili / iletişim</Th>
                <Th>Personel</Th>
                <Th className="hidden md:table-cell">Kayıt</Th>
                <Th className="text-right">İşlem</Th>
              </tr>
            </thead>
            <tbody>
              {companies.data.map((c) => (
                <tr key={c.id}>
                  <Td>
                    <div className="font-medium">{c.name}</div>
                    {c.taxNumber && <div className="text-xs text-muted">VKN {c.taxNumber}</div>}
                    {!c.isActive && (
                      <div className="mt-1">
                        <Badge>Pasif</Badge>
                      </div>
                    )}
                  </Td>
                  <Td className="hidden text-muted sm:table-cell">
                    {c.contactName ?? '—'}
                    {c.contactPhone && <div>{c.contactPhone}</div>}
                  </Td>
                  <Td className="tabular-nums">{c.staffCount}</Td>
                  <Td className="hidden text-muted md:table-cell">{fmtDate(c.createdAt)}</Td>
                  <Td className="text-right">
                    <div className="flex justify-end gap-1.5">
                      <Button size="sm" variant="secondary" onClick={() => setStaffOf(c)}>
                        <Users className="size-4" /> Personel
                      </Button>
                      {isAdmin && (
                        <Button size="sm" variant="ghost" onClick={() => setEditing(c)} aria-label={`${c.name} düzenle`}>
                          <Pencil className="size-4" />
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

      {editing && (
        <CompanyDialog
          company={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => {
            setEditing(null)
            qc.invalidateQueries({ queryKey: ['companies'] })
          }}
        />
      )}
      {staffOf && <StaffDialog company={staffOf} onClose={() => setStaffOf(null)} />}
    </>
  )
}

function CompanyDialog({ company, onClose, onSaved }: { company: Company | null; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState({
    name: company?.name ?? '',
    taxNumber: company?.taxNumber ?? '',
    contactName: company?.contactName ?? '',
    contactPhone: company?.contactPhone ?? '',
    isActive: company?.isActive ?? true,
  })
  const set = (k: 'name' | 'taxNumber' | 'contactName' | 'contactPhone') => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [k]: e.target.value }))

  const save = useMutation({
    mutationFn: () => (company ? api.put(`/api/companies/${company.id}`, form) : api.post('/api/companies', form)),
    onSuccess: onSaved,
  })

  return (
    <Modal
      open
      onClose={onClose}
      title={company ? 'Firmayı düzenle' : 'Firma ekle'}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button loading={save.isPending} disabled={!form.name.trim()} onClick={() => save.mutate()}>
            Kaydet
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        {save.error && <Alert>{errorMessage(save.error)}</Alert>}
        <Field label="Firma adı" required>
          {(id) => <Input id={id} value={form.name} onChange={set('name')} />}
        </Field>
        <Field label="Vergi numarası">
          {(id) => <Input id={id} value={form.taxNumber} onChange={set('taxNumber')} inputMode="numeric" />}
        </Field>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Yetkili kişi">
            {(id) => <Input id={id} value={form.contactName} onChange={set('contactName')} />}
          </Field>
          <Field label="Telefon">
            {(id) => <Input id={id} type="tel" value={form.contactPhone} onChange={set('contactPhone')} />}
          </Field>
        </div>
        {company && (
          <label className="flex items-start gap-2.5 text-sm">
            <input
              type="checkbox"
              className="mt-0.5 accent-[var(--color-accent)]"
              checked={form.isActive}
              onChange={(e) => setForm((f) => ({ ...f, isActive: e.target.checked }))}
            />
            <span>
              Aktif
              <span className="block text-xs text-muted">Pasif firma kayıt ekranında görünmez ve yeni personel bağlanamaz.</span>
            </span>
          </label>
        )}
      </div>
    </Modal>
  )
}

function StaffDialog({ company, onClose }: { company: Company; onClose: () => void }) {
  const staff = useQuery({ queryKey: ['company-staff', company.id], queryFn: () => api.get<Staff[]>(`/api/companies/${company.id}/staff`) })
  return (
    <Modal open wide onClose={onClose} title={`${company.name} — personel`}>
      <div className="-mx-5 -my-4">
        {staff.isPending ? (
          <Spinner />
        ) : staff.error ? (
          <div className="p-4">
            <Alert>{errorMessage(staff.error)}</Alert>
          </div>
        ) : staff.data.length === 0 ? (
          <EmptyState title="Bu firmaya bağlı personel yok" />
        ) : (
          <StaffTable rows={staff.data} />
        )}
      </div>
    </Modal>
  )
}
