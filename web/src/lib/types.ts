export type Role =
  | 'Admin'
  | 'CompanyRep'
  | 'Worker'
  | 'Engineer'
  | 'AreaOwner'
  | 'ShiftEngineer'
  | 'PermitAuthority'
  | 'HseSpecialist'
  | 'Manager'

export type UserStatus = 'Pending' | 'Active' | 'Rejected' | 'Suspended'

export const ROLE_LABELS: Record<Role, string> = {
  Admin: 'Sistem admini',
  CompanyRep: 'Firma yetkilisi',
  Worker: 'Çalışan',
  Engineer: 'Mühendis',
  AreaOwner: 'Alan sorumlusu',
  ShiftEngineer: 'Vardiya mühendisi',
  PermitAuthority: 'İşi yapacak yetkili',
  HseSpecialist: 'İSG uzmanı',
  Manager: 'Müdür',
}

export const ROLE_HINTS: Record<Role, string> = {
  Admin: 'Kullanıcı, rol, firma ve şablon yönetimi. Tek başına resmî onaycı değildir.',
  CompanyRep: 'Yüklenici firma adına taslak açar, ekibini seçer.',
  Worker: 'Yüklenici çalışanı; izni okur, beyan ve imza verir.',
  Engineer: 'Firma taslağını inceler; gerekçeli iade/ret.',
  AreaOwner: 'Alan güvenliği; başlangıç, durdurma, uzatma, kapanış.',
  ShiftEngineer: 'Sıralı başlangıç onayı ve aynı gün uzatma.',
  PermitAuthority: 'Fabrikadaki yetkili mühendis; son başlangıç onayı ve kapanış.',
  HseSpecialist: 'Belge doğrulama, ilave onay, durdurma, denetim, acil durum.',
  Manager: 'Tüm izinleri ve geçmişi görür; salt görüntüleme.',
}

/** Bir firmaya bağlı (yüklenici) roller. Fabrika rolleriyle aynı hesapta birleşemez. */
export const COMPANY_ROLES: Role[] = ['CompanyRep', 'Worker']
export const FACTORY_ROLES: Role[] = [
  'Engineer',
  'AreaOwner',
  'ShiftEngineer',
  'PermitAuthority',
  'HseSpecialist',
  'Manager',
  'Admin',
]
export const REQUESTABLE_ROLES: Role[] = [...COMPANY_ROLES, ...FACTORY_ROLES.filter((r) => r !== 'Admin')]

export const STATUS_LABELS: Record<UserStatus, string> = {
  Pending: 'Onay bekliyor',
  Active: 'Aktif',
  Rejected: 'Reddedildi',
  Suspended: 'Askıda',
}

export interface CompanyRef {
  id: string
  name: string
}

export interface Me {
  id: string
  email: string
  fullName: string
  phone: string | null
  roles: Role[]
  company: CompanyRef | null
  mustChangePassword: boolean
}

export interface UserListItem {
  id: string
  email: string
  fullName: string
  phone: string | null
  status: UserStatus
  statusReason: string | null
  roles: Role[]
  company: CompanyRef | null
  requestedRole: Role | null
  requestedCompany: CompanyRef | null
  createdAt: string
  lastLoginAt: string | null
}

export interface Company {
  id: string
  name: string
  taxNumber: string | null
  contactName: string | null
  contactPhone: string | null
  isActive: boolean
  staffCount: number
  createdAt: string
}

export interface Staff {
  id: string
  fullName: string
  email: string
  phone: string | null
  status: UserStatus
  roles: Role[]
}

export interface AuditRow {
  id: number
  at: string
  action: string
  entityType: string
  entityId: string
  details: string | null
  actorId: string | null
  actorName: string | null
}

export interface TemporaryPassword {
  userId: string
  temporaryPassword: string
}

export function isCompanyRole(r: Role) {
  return COMPANY_ROLES.includes(r)
}
