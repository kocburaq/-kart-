/** Sunucudaki FormSchema'nın istemci karşılığı. Doğrulamanın asıl kaynağı sunucudur. */

export type Tone = 'ok' | 'warn' | 'danger' | 'neutral' | 'info' | 'accent'

export interface OptionDef {
  value: string
  label: string
  other?: boolean
  locked?: boolean
  attach?: string[]
  detail?: string
  tone?: Tone
}

export interface ChecklistItem {
  id: string
  code?: string
  label: string
  detail?: string
  options?: OptionDef[]
  optionsRequired?: boolean
  inputLabel?: string
}

export interface FactorDef {
  id: string
  label: string
  min?: number
  max: number
  help?: string
}

export interface BandDef {
  max: number
  label: string
  tone?: Tone
}

export interface ColumnDef {
  id: string
  label: string
  required?: boolean
}

export type FieldType =
  | 'text'
  | 'textarea'
  | 'number'
  | 'date'
  | 'time'
  | 'checkbox'
  | 'choice'
  | 'checklist'
  | 'riskScore'
  | 'table'
  | 'signature'
  | 'info'

export interface FieldDef {
  id: string
  type: FieldType
  label?: string
  help?: string
  required?: boolean
  maxLength?: number
  placeholder?: string
  min?: number
  max?: number
  multiple?: boolean
  options?: OptionDef[]
  columnCount?: number
  answers?: OptionDef[]
  items?: ChecklistItem[]
  blockingAnswers?: string[]
  factors?: FactorDef[]
  bands?: BandDef[]
  tableColumns?: ColumnDef[]
  minRows?: number
  maxRows?: number
  signerRole?: string
  statement?: string
  stage?: string
  text?: string
}

export interface SectionDef {
  id: string
  title: string
  description?: string
  fields: FieldDef[]
}

export interface FormSchema {
  title: string
  subtitle?: string
  documentNo?: string
  intro?: string
  sections: SectionDef[]
  rules?: unknown[]
}

// ---- Veri biçimleri
export interface ChoiceValue {
  selected: string[]
  other?: string
}
export interface ChecklistEntry {
  answer?: string
  options?: string[]
  input?: string
  note?: string
}
export type ChecklistValue = Record<string, ChecklistEntry>
export type RiskValue = Record<string, number>
export type TableValue = Record<string, string>[]
export type FormData = Record<string, unknown>

export interface Issue {
  formId: string | null
  sectionId: string | null
  fieldId: string | null
  itemId: string | null
  message: string
}

export function selectedOf(field: FieldDef, value: unknown): string[] {
  const sel = (value as ChoiceValue | undefined)?.selected ?? []
  const locked = field.options?.filter((o) => o.locked).map((o) => o.value) ?? []
  return [...new Set([...sel, ...locked])]
}

export function riskTotal(field: FieldDef, value: unknown): number | null {
  const v = (value ?? {}) as RiskValue
  let total = 0
  for (const f of field.factors ?? []) {
    if (typeof v[f.id] !== 'number') return null
    total += v[f.id]!
  }
  return total
}

export function riskBand(field: FieldDef, score: number): BandDef | undefined {
  return [...(field.bands ?? [])].sort((a, b) => a.max - b.max).find((b) => score <= b.max)
}

export const STAGE_LABELS: Record<string, string> = {
  team: 'Ekip beyanı',
  start: 'Başlangıç onayı',
  extend: 'Uzatma',
  close: 'Kapanış',
  post60: 'İş bitiminden 60 dk sonra',
  post180: 'İş bitiminden 3 saat sonra',
}

/** Bir formda veri tutan alan sayısı ile doldurulmuş olanların sayısı (ilerleme göstergesi). */
export function progress(schema: FormSchema, data: FormData): { filled: number; total: number } {
  let filled = 0
  let total = 0
  for (const s of schema.sections)
    for (const f of s.fields) {
      if (f.type === 'signature' || f.type === 'info') continue
      if (f.type === 'checklist') {
        const v = (data[f.id] ?? {}) as ChecklistValue
        total += f.items?.length ?? 0
        filled += f.items?.filter((i) => v[i.id]?.answer).length ?? 0
        continue
      }
      total++
      const v = data[f.id]
      if (f.type === 'choice' ? selectedOf(f, v).length > 0 : f.type === 'riskScore' ? riskTotal(f, v) !== null : f.type === 'table' ? (v as TableValue | undefined)?.length : v !== undefined && v !== '' && v !== null)
        filled++
    }
  return { filled, total }
}
