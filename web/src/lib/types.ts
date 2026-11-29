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

// ---- Şablonlar ve iş kartları

export type TemplateKind = 'Main' | 'Supplement'
export type TemplateVersionStatus = 'Draft' | 'Published' | 'Retired'
export type PermitStatus = 'Draft' | 'Submitted' | 'Cancelled'

export const PERMIT_STATUS_LABELS: Record<PermitStatus, string> = {
  Draft: 'Taslak',
  Submitted: 'Mühendis kontrolünde',
  Cancelled: 'İptal edildi',
}

export const VERSION_STATUS_LABELS: Record<TemplateVersionStatus, string> = {
  Draft: 'Taslak',
  Published: 'Yayında',
  Retired: 'Eski sürüm',
}

export interface TemplateVersionRef {
  id: string
  version: number
  status: TemplateVersionStatus
  createdAt: string
  publishedAt: string | null
  changeNote: string | null
}

export interface TemplateSummary {
  id: string
  code: string
  name: string
  shortCode: string
  kind: TemplateKind
  sourceNote: string | null
  published: TemplateVersionRef | null
  draft: TemplateVersionRef | null
  versionCount: number
  attachedBy: string[]
  outline: { sectionId: string; title: string; fieldCount: number }[]
}

export interface TemplateVersion {
  id: string
  templateId: string
  code: string
  name: string
  shortCode: string
  kind: TemplateKind
  version: number
  status: TemplateVersionStatus
  schema: import('./forms').FormSchema
  changeNote: string | null
  createdAt: string
  publishedAt: string | null
}

export interface PermitMember {
  userId: string
  fullName: string
  email: string
  isLeader: boolean
  eligible: boolean
}

export interface PermitForm {
  id: string
  kind: TemplateKind
  source: string | null
  templateId: string
  templateCode: string
  templateName: string
  shortCode: string
  versionId: string
  version: number
  versionStatus: TemplateVersionStatus
  schema: import('./forms').FormSchema
  data: import('./forms').FormData
}

export interface PermitDetail {
  id: string
  serialNo: string
  title: string
  status: PermitStatus
  company: CompanyRef
  workDate: string
  startTime: string
  endTime: string
  revision: number
  createdAt: string
  createdByName: string | null
  updatedAt: string
  submittedAt: string | null
  submittedByName: string | null
  submittedRevision: number | null
  canEdit: boolean
  members: PermitMember[]
  forms: PermitForm[]
  issues: import('./forms').Issue[]
  warnings: string[]
  templateNames: Record<string, string>
}

export interface PermitListItem {
  id: string
  serialNo: string
  title: string
  status: PermitStatus
  company: CompanyRef
  workDate: string
  startTime: string
  endTime: string
  forms: string[]
  memberCount: number
  updatedAt: string
}

export interface Candidate {
  id: string
  fullName: string
  email: string
}

export function isCompanyRole(r: Role) {
  return COMPANY_ROLES.includes(r)
}
