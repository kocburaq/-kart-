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
  | 'SeniorApprover'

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
  SeniorApprover: 'Üst onay yetkilisi',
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
  SeniorApprover: 'Müdür/direktör özel onayları: JSA risk 9–10, 15 dk üstü kurtarma, temiz hava tüplü kapalı alan.',
}

/** Bir firmaya bağlı (yüklenici) roller. Fabrika rolleriyle aynı hesapta birleşemez. */
export const COMPANY_ROLES: Role[] = ['CompanyRep', 'Worker']
export const FACTORY_ROLES: Role[] = [
  'Engineer',
  'AreaOwner',
  'ShiftEngineer',
  'PermitAuthority',
  'HseSpecialist',
  'SeniorApprover',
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
export type PermitStatus =
  | 'Draft'
  | 'Submitted'
  | 'Cancelled'
  | 'Rejected'
  | 'TeamSigning'
  | 'SiteApproval'
  | 'Ready'
  | 'Active'
  | 'Stopped'
  | 'Expired'
  | 'Closed'

export const PERMIT_STATUS_LABELS: Record<PermitStatus, string> = {
  Draft: 'Taslak',
  Submitted: 'Mühendis kontrolünde',
  Cancelled: 'İptal edildi',
  Rejected: 'Reddedildi',
  TeamSigning: 'Ekip imzası bekleniyor',
  SiteApproval: 'Saha onayında',
  Ready: 'Başlama saati bekleniyor',
  Active: 'Aktif',
  Stopped: 'Durduruldu',
  Expired: 'Süresi doldu',
  Closed: 'Kapandı',
}

export function permitStatusTone(s: PermitStatus): 'neutral' | 'info' | 'danger' | 'ok' | 'warn' | 'accent' {
  switch (s) {
    case 'Active':
      return 'ok'
    case 'Stopped':
    case 'Rejected':
      return 'danger'
    case 'Expired':
      return 'warn'
    case 'Submitted':
    case 'TeamSigning':
    case 'SiteApproval':
    case 'Ready':
      return 'info'
    case 'Closed':
      return 'accent'
    default:
      return 'neutral'
  }
}

// ---- Onay akışı

export type ApprovalKind = 'EngineerReview' | 'WorkerSign' | 'AreaOwner' | 'ShiftEngineer' | 'PermitAuthority' | 'Hse' | 'Senior'

export interface ApprovalInfo {
  userId: string
  userName: string
  at: string
  comment: string | null
  signatureId: string | null
  photos: string[]
  measurements: { oksijen?: number; lel?: number | null; sicaklik?: number } | null
}

export interface WorkflowStep {
  key: ApprovalKind
  label: string
  role: Role
  status: 'done' | 'current' | 'pending'
  reason: string | null
  approvals: ApprovalInfo[]
  waiting: string[]
}

export type PermitEventType =
  | 'Submitted'
  | 'Returned'
  | 'Rejected'
  | 'Reviewed'
  | 'WorkerSigned'
  | 'Approved'
  | 'Activated'
  | 'Stopped'
  | 'AlarmStopped'
  | 'RestartSigned'
  | 'Restarted'
  | 'ExtensionRequested'
  | 'Extended'
  | 'Expired'
  | 'CloseSigned'
  | 'Closed'
  | 'PostCheck'

export interface PermitEvent {
  type: PermitEventType
  at: string
  userName: string | null
  role: Role | null
  note: string | null
  signatureId: string | null
  data: { photos?: string[]; [k: string]: unknown } | null
}

export interface Workflow {
  cycle: number
  stateVersion: number
  returnReason: string | null
  rejectReason: string | null
  startsAt: string
  endsAt: string
  windowEndsAt: string
  originalEndTime: string | null
  activatedAt: string | null
  closedAt: string | null
  steps: WorkflowStep[]
  actions: string[]
  needsMeasurements: boolean
  stop: {
    at: string
    byName: string | null
    role: Role | null
    reason: string | null
    byAlarm: boolean
    firstSignerName: string | null
    firstSignerRole: Role | null
    correction: string | null
  } | null
  pendingExtension: { newEndTime: string; byName: string | null; reason: string | null } | null
  closeFirstName: string | null
  closeFirstRole: Role | null
  postChecks: { minutes: number; dueAt: string; done: boolean; byName: string | null; at: string | null }[]
  events: PermitEvent[]
}

export interface InboxItem {
  permit: PermitListItem
  actions: string[]
  summary: string
}

export interface Alarm {
  active: boolean
  id: string | null
  reason: string | null
  startedAt: string | null
  startedByName: string | null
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
  workflow: Workflow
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
