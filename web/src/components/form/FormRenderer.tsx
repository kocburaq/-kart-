import { Lock, Paperclip, PenLine, Plus, Trash2 } from 'lucide-react'
import { Badge, Button, cx } from '@/components/ui'
import {
  STAGE_LABELS,
  riskBand,
  riskTotal,
  selectedOf,
  type ChecklistValue,
  type ChoiceValue,
  type FieldDef,
  type FormData,
  type FormSchema,
  type Issue,
  type RiskValue,
  type SectionDef,
  type TableValue,
  type Tone,
} from '@/lib/forms'
import { ROLE_LABELS, type Role } from '@/lib/types'

/**
 * Alan değişikliği bir güncelleyici fonksiyon olarak iletilir: art arda hızlı değişikliklerde (çift dokunma,
 * yavaş cihaz) her biri bir önceki çizimin eski değerine değil, en güncel veriye uygulanır.
 */
export type FieldUpdate = (prev: unknown) => unknown

/** FormData üzerinde tek alanı güncellemek için yardımcı. */
export function applyFieldUpdate(data: FormData, fieldId: string, update: FieldUpdate): FormData {
  return { ...data, [fieldId]: update(data[fieldId]) }
}

interface Props {
  schema: FormSchema
  data: FormData
  onChange?: (fieldId: string, update: FieldUpdate) => void
  issues?: Issue[]
  /** Kâğıt benzeri salt okunur görünüm (önizleme ve gönderilmiş kartlar). */
  readOnly?: boolean
  /** Ek form şablon kodu → ad (seçimlerin hangi formu bağlayacağını göstermek için). */
  attachNames?: Record<string, string>
  sectionAnchorPrefix?: string
}

const inputCls =
  'w-full rounded-lg border border-border bg-surface px-3 text-sm text-text placeholder:text-muted/70 focus:border-accent focus:outline-none'

const toneClasses: Record<Tone, { on: string; off: string }> = {
  ok: { on: 'bg-ok text-white border-ok', off: 'hover:border-ok hover:text-ok' },
  danger: { on: 'bg-danger text-white border-danger', off: 'hover:border-danger hover:text-danger' },
  warn: { on: 'bg-warn text-white border-warn', off: 'hover:border-warn hover:text-warn' },
  neutral: { on: 'bg-muted text-surface border-muted', off: 'hover:border-muted' },
  info: { on: 'bg-info text-white border-info', off: 'hover:border-info' },
  accent: { on: 'bg-accent text-brand border-accent', off: 'hover:border-accent' },
}

export function FormRenderer({ schema, data, onChange, issues = [], readOnly, attachNames = {}, sectionAnchorPrefix = 'sec' }: Props) {
  const set = (id: string, update: FieldUpdate) => onChange?.(id, update)

  return (
    <div className="space-y-5">
      {schema.intro && <p className="rounded-lg bg-surface-2 px-4 py-3 text-sm text-muted">{schema.intro}</p>}
      {schema.sections.map((s) => (
        <Section
          key={s.id}
          section={s}
          anchor={`${sectionAnchorPrefix}-${s.id}`}
          data={data}
          set={set}
          issues={issues.filter((i) => i.sectionId === s.id)}
          readOnly={readOnly}
          attachNames={attachNames}
        />
      ))}
    </div>
  )
}

function Section({
  section,
  anchor,
  data,
  set,
  issues,
  readOnly,
  attachNames,
}: {
  section: SectionDef
  anchor: string
  data: FormData
  set: (id: string, update: FieldUpdate) => void
  issues: Issue[]
  readOnly?: boolean
  attachNames: Record<string, string>
}) {
  return (
    <section id={anchor} className={cx('scroll-mt-24 rounded-xl border bg-surface', issues.length && !readOnly ? 'border-danger/40' : 'border-border')}>
      <header className="flex items-start justify-between gap-3 border-b border-border px-4 py-3 sm:px-5">
        <div>
          <h3 className="font-semibold">{section.title}</h3>
          {section.description && <p className="mt-0.5 text-sm text-muted">{section.description}</p>}
        </div>
        {!readOnly && issues.length > 0 && <Badge tone="danger">{issues.length} eksik</Badge>}
      </header>
      <div className="space-y-5 px-4 py-4 sm:px-5">
        {section.fields.map((f) => (
          <Field key={f.id} field={f} value={data[f.id]} onChange={(u) => set(f.id, u)} issues={issues.filter((i) => i.fieldId === f.id)} readOnly={readOnly} attachNames={attachNames} />
        ))}
      </div>
    </section>
  )
}

function FieldLabel({ field, htmlFor }: { field: FieldDef; htmlFor?: string }) {
  if (!field.label) return null
  return (
    <label htmlFor={htmlFor} className="mb-1.5 block text-sm font-medium">
      {field.label}
      {field.required && <span className="ml-0.5 text-danger">*</span>}
    </label>
  )
}

function FieldIssues({ issues }: { issues: Issue[] }) {
  if (!issues.length) return null
  return (
    <ul className="mt-1.5 space-y-0.5">
      {issues.map((i, n) => (
        <li key={n} className="text-xs text-danger">
          {i.message}
        </li>
      ))}
    </ul>
  )
}

function Empty() {
  return <span className="text-muted">—</span>
}

function Field({
  field: f,
  value,
  onChange,
  issues,
  readOnly,
  attachNames,
}: {
  field: FieldDef
  value: unknown
  onChange: (update: FieldUpdate) => void
  issues: Issue[]
  readOnly?: boolean
  attachNames: Record<string, string>
}) {
  const id = `f-${f.id}`
  const setValue = (v: unknown) => onChange(() => v)
  const fieldIssues = issues.filter((i) => !i.itemId)
  const invalid = !readOnly && fieldIssues.length > 0

  switch (f.type) {
    case 'info':
      return <p className="text-sm text-muted">{f.text}</p>

    case 'text':
    case 'date':
    case 'time':
    case 'number':
      return (
        <div>
          <FieldLabel field={f} htmlFor={id} />
          {readOnly ? (
            <p className="min-h-6 text-sm">{value === undefined || value === '' ? <Empty /> : String(value)}</p>
          ) : (
            <input
              id={id}
              type={f.type}
              className={cx(inputCls, 'h-10', invalid && 'border-danger')}
              value={value === undefined || value === null ? '' : String(value)}
              maxLength={f.maxLength}
              min={f.min}
              max={f.max}
              step={f.type === 'number' ? 'any' : undefined}
              placeholder={f.placeholder}
              onChange={(e) => {
                const raw = e.target.value
                setValue(f.type === 'number' ? (raw === '' ? undefined : Number(raw)) : raw)
              }}
            />
          )}
          {f.help && <p className="mt-1 text-xs text-muted">{f.help}</p>}
          <FieldIssues issues={fieldIssues} />
        </div>
      )

    case 'textarea':
      return (
        <div>
          <FieldLabel field={f} htmlFor={id} />
          {readOnly ? (
            <p className="min-h-6 text-sm whitespace-pre-wrap">{value ? String(value) : <Empty />}</p>
          ) : (
            <textarea
              id={id}
              className={cx(inputCls, 'min-h-24 py-2', invalid && 'border-danger')}
              value={(value as string) ?? ''}
              maxLength={f.maxLength}
              placeholder={f.placeholder}
              onChange={(e) => setValue(e.target.value)}
            />
          )}
          {f.help && <p className="mt-1 text-xs text-muted">{f.help}</p>}
          <FieldIssues issues={fieldIssues} />
        </div>
      )

    case 'checkbox':
      return (
        <div>
          <label className="flex items-start gap-2.5 text-sm">
            <input type="checkbox" disabled={readOnly} className="mt-0.5 accent-[var(--color-accent)]" checked={!!value} onChange={(e) => setValue(e.target.checked)} />
            <span>
              {f.label}
              {f.required && <span className="ml-0.5 text-danger">*</span>}
            </span>
          </label>
          <FieldIssues issues={fieldIssues} />
        </div>
      )

    case 'choice':
      return <ChoiceField field={f} value={value as ChoiceValue | undefined} onChange={onChange} issues={fieldIssues} readOnly={readOnly} attachNames={attachNames} />

    case 'checklist':
      return <ChecklistField field={f} value={(value ?? {}) as ChecklistValue} onChange={onChange} issues={issues} readOnly={readOnly} />

    case 'riskScore':
      return <RiskField field={f} value={(value ?? {}) as RiskValue} onChange={onChange} issues={fieldIssues} readOnly={readOnly} />

    case 'table':
      return <TableField field={f} value={(value ?? []) as TableValue} onChange={onChange} issues={fieldIssues} readOnly={readOnly} />

    case 'signature':
      return <SignatureField field={f} />
  }
}

function ChoiceField({
  field: f,
  value,
  onChange,
  issues,
  readOnly,
  attachNames,
}: {
  field: FieldDef
  value: ChoiceValue | undefined
  onChange: (update: FieldUpdate) => void
  issues: Issue[]
  readOnly?: boolean
  attachNames: Record<string, string>
}) {
  const selected = selectedOf(f, value)
  const otherSelected = f.options?.some((o) => o.other && selected.includes(o.value))
  const cols = f.columnCount ?? 1

  function toggle(v: string) {
    onChange((prev) => {
      const cur = selectedOf(f, prev)
      const next = f.multiple ? (cur.includes(v) ? cur.filter((x) => x !== v) : [...cur, v]) : [v]
      return { ...(prev as ChoiceValue | undefined), selected: next }
    })
  }

  if (readOnly) {
    const chosen = f.options?.filter((o) => selected.includes(o.value)) ?? []
    return (
      <div>
        <FieldLabel field={f} />
        {chosen.length === 0 ? (
          <Empty />
        ) : (
          <ul className={cx('grid gap-x-6 gap-y-1 text-sm', cols >= 2 && 'sm:grid-cols-2', cols >= 3 && 'lg:grid-cols-3')}>
            {chosen.map((o) => (
              <li key={o.value} className="flex gap-2">
                <span className="text-ok">✓</span>
                <span>
                  {o.label}
                  {o.other && value?.other && <>: {value.other}</>}
                </span>
              </li>
            ))}
          </ul>
        )}
      </div>
    )
  }

  return (
    <div>
      <FieldLabel field={f} />
      <div className={cx('grid gap-2', cols >= 2 && 'sm:grid-cols-2', cols >= 3 && 'lg:grid-cols-3')}>
        {f.options?.map((o) => {
          const on = selected.includes(o.value)
          return (
            <label
              key={o.value}
              className={cx(
                'flex cursor-pointer items-start gap-2.5 rounded-lg border px-3 py-2 text-sm transition',
                on ? 'border-accent bg-accent-soft/60' : 'border-border hover:bg-surface-2',
                o.locked && 'cursor-default',
              )}
            >
              <input
                type={f.multiple ? 'checkbox' : 'radio'}
                className="mt-0.5 accent-[var(--color-accent)]"
                checked={on}
                disabled={o.locked}
                onChange={() => toggle(o.value)}
              />
              <span className="min-w-0 flex-1">
                <span className="flex flex-wrap items-center gap-1.5">
                  {o.label}
                  {o.locked && <Lock className="size-3 text-muted" aria-label="Zorunlu" />}
                  {o.attach?.map((code) => (
                    <span key={code} className="inline-flex items-center gap-0.5 rounded bg-info-soft px-1.5 text-[11px] text-info" title="Seçilince karta ek form bağlanır">
                      <Paperclip className="size-3" />
                      {attachNames[code] ?? code}
                    </span>
                  ))}
                </span>
                {o.detail && <span className="mt-0.5 block text-xs text-muted">{o.detail}</span>}
              </span>
            </label>
          )
        })}
      </div>
      {otherSelected && (
        <input
          className={cx(inputCls, 'mt-2 h-10')}
          placeholder="“Diğer” için açıklama"
          value={value?.other ?? ''}
          maxLength={500}
          onChange={(e) => {
            const other = e.target.value
            onChange((prev) => ({ selected: selectedOf(f, prev), other }))
          }}
        />
      )}
      {f.help && <p className="mt-1.5 text-xs text-muted">{f.help}</p>}
      <FieldIssues issues={issues} />
    </div>
  )
}

function ChecklistField({
  field: f,
  value,
  onChange,
  issues,
  readOnly,
}: {
  field: FieldDef
  value: ChecklistValue
  onChange: (update: FieldUpdate) => void
  issues: Issue[]
  readOnly?: boolean
}) {
  const answers = f.answers ?? []
  type Entry = ChecklistValue[string]
  const update = (itemId: string, fn: (entry: Entry) => Entry) =>
    onChange((prev) => {
      const cur = (prev ?? {}) as ChecklistValue
      return { ...cur, [itemId]: fn(cur[itemId] ?? {}) }
    })
  // Bilinçli olarak "tümünü işaretle" kısayolu yok: güvenlik maddeleri tek tek okunup cevaplanmalı.
  const answered = f.items?.filter((i) => value[i.id]?.answer).length ?? 0

  return (
    <div>
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm font-medium">
          {f.label}
          {f.required && <span className="ml-0.5 text-danger">*</span>}
        </p>
        <span className="text-xs text-muted tabular-nums">
          {answered}/{f.items?.length ?? 0} cevaplandı
        </span>
      </div>
      <ol className="divide-y divide-border rounded-lg border border-border">
        {f.items?.map((item, n) => {
          const entry = value[item.id] ?? {}
          const itemIssues = issues.filter((i) => i.itemId === item.id)
          const positive = entry.answer === answers[0]?.value
          return (
            <li key={item.id} className={cx('px-3 py-3 sm:px-4', itemIssues.length && !readOnly && 'bg-danger-soft/40')}>
              <div className="flex flex-col gap-3 md:flex-row md:items-start">
                <div className="min-w-0 flex-1 text-sm">
                  <span className="mr-1.5 font-semibold text-muted tabular-nums">{item.code ?? n + 1}.</span>
                  {item.label}
                  {item.detail && <p className="mt-1 text-xs leading-relaxed text-muted">{item.detail}</p>}
                </div>
                {readOnly ? (
                  <div className="shrink-0">
                    {entry.answer ? (
                      <Badge tone={(answers.find((a) => a.value === entry.answer)?.tone as 'ok') ?? 'neutral'}>
                        {answers.find((a) => a.value === entry.answer)?.label}
                      </Badge>
                    ) : (
                      <Empty />
                    )}
                  </div>
                ) : (
                  <div className="flex shrink-0 gap-1" role="radiogroup" aria-label={`${item.code ?? n + 1}. madde cevabı`}>
                    {answers.map((a) => {
                      const on = entry.answer === a.value
                      const t = toneClasses[a.tone ?? 'neutral']
                      return (
                        <button
                          key={a.value}
                          type="button"
                          role="radio"
                          aria-checked={on}
                          onClick={() => update(item.id, (e) => ({ ...e, answer: e.answer === a.value ? undefined : a.value }))}
                          className={cx('h-8 rounded-md border px-2.5 text-xs font-medium whitespace-nowrap transition', on ? t.on : cx('border-border bg-surface text-muted', t.off))}
                        >
                          {a.label}
                        </button>
                      )
                    })}
                  </div>
                )}
              </div>

              {item.options && item.options.length > 0 && (readOnly ? (entry.options?.length ?? 0) > 0 : positive || (entry.options?.length ?? 0) > 0) && (
                <div className="mt-2.5 flex flex-wrap gap-1.5">
                  {item.options.map((o) => {
                    const on = entry.options?.includes(o.value) ?? false
                    if (readOnly && !on) return null
                    return (
                      <label key={o.value} className={cx('inline-flex items-center gap-1.5 rounded-md border px-2 py-1 text-xs', on ? 'border-accent bg-accent-soft/60' : 'border-border', !readOnly && 'cursor-pointer')}>
                        {!readOnly && (
                          <input
                            type="checkbox"
                            className="accent-[var(--color-accent)]"
                            checked={on}
                            onChange={() =>
                              update(item.id, (e) => ({
                                ...e,
                                options: e.options?.includes(o.value) ? e.options.filter((x) => x !== o.value) : [...(e.options ?? []), o.value],
                              }))
                            }
                          />
                        )}
                        {o.label}
                      </label>
                    )
                  })}
                </div>
              )}

              {item.inputLabel && (positive || entry.input) && (
                <div className="mt-2.5">
                  {readOnly ? (
                    <p className="text-xs">
                      <span className="text-muted">{item.inputLabel}:</span> {entry.input || <Empty />}
                    </p>
                  ) : (
                    <input className={cx(inputCls, 'h-9 max-w-sm')} placeholder={item.inputLabel} value={entry.input ?? ''} maxLength={300} onChange={(ev) => {
                      const input = ev.target.value
                      update(item.id, (e) => ({ ...e, input }))
                    }} />
                  )}
                </div>
              )}
              {!readOnly && <FieldIssues issues={itemIssues} />}
            </li>
          )
        })}
      </ol>
      <FieldIssues issues={issues.filter((i) => !i.itemId)} />
    </div>
  )
}

function RiskField({ field: f, value, onChange, issues, readOnly }: { field: FieldDef; value: RiskValue; onChange: (update: FieldUpdate) => void; issues: Issue[]; readOnly?: boolean }) {
  const total = riskTotal(f, value)
  const band = total === null ? undefined : riskBand(f, total)
  const max = (f.factors ?? []).reduce((s, x) => s + x.max, 0)

  return (
    <div>
      <FieldLabel field={f} />
      <div className="grid gap-4 lg:grid-cols-[1fr_auto]">
        <div className="space-y-3">
          {f.factors?.map((factor) => (
            <div key={factor.id}>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="text-sm">
                  {factor.label} <span className="text-muted">({factor.min ?? 0}–{factor.max})</span>
                </p>
                {readOnly ? (
                  <span className="font-semibold tabular-nums">{value[factor.id] ?? '—'}</span>
                ) : (
                  <div className="flex gap-1">
                    {Array.from({ length: factor.max - (factor.min ?? 0) + 1 }, (_, k) => k + (factor.min ?? 0)).map((n) => (
                      <button
                        key={n}
                        type="button"
                        onClick={() => onChange((prev) => ({ ...(prev as RiskValue | undefined), [factor.id]: n }))}
                        className={cx(
                          'size-8 rounded-md border text-sm font-medium tabular-nums transition',
                          value[factor.id] === n ? 'border-brand bg-brand text-brand-fg' : 'border-border bg-surface text-muted hover:border-accent',
                        )}
                        aria-pressed={value[factor.id] === n}
                      >
                        {n}
                      </button>
                    ))}
                  </div>
                )}
              </div>
              {factor.help && !readOnly && <p className="mt-1 text-xs text-muted">{factor.help}</p>}
            </div>
          ))}
        </div>
        <div className="flex min-w-40 flex-col items-center justify-center rounded-lg bg-surface-2 px-5 py-4 text-center">
          <p className="text-xs text-muted">Skor</p>
          <p className="text-3xl font-semibold tabular-nums">
            {total ?? '–'}
            <span className="text-base text-muted">/{max}</span>
          </p>
          {band ? <Badge tone={(band.tone as 'ok') ?? 'neutral'}>{band.label}</Badge> : <span className="text-xs text-muted">Tüm değerleri girin</span>}
          <div className="mt-3 flex h-2 w-28 overflow-hidden rounded-full">
            {(f.bands ?? []).map((b) => (
              <span
                key={b.max}
                className={cx('flex-1', b.tone === 'ok' ? 'bg-ok' : b.tone === 'warn' ? 'bg-warn' : 'bg-danger', band && band.max !== b.max && 'opacity-25')}
              />
            ))}
          </div>
        </div>
      </div>
      {f.help && <p className="mt-2 text-xs text-muted">{f.help}</p>}
      <FieldIssues issues={issues} />
    </div>
  )
}

function TableField({ field: f, value, onChange, issues, readOnly }: { field: FieldDef; value: TableValue; onChange: (update: FieldUpdate) => void; issues: Issue[]; readOnly?: boolean }) {
  const cols = f.tableColumns ?? []
  // Düzenlemede en az bir boş satır gösterilir.
  const rowsOf = (v: unknown): TableValue => ((v as TableValue | undefined)?.length ? (v as TableValue) : [{}])
  const rows = readOnly ? value : rowsOf(value)
  const setCell = (r: number, c: string, v: string) => onChange((prev) => rowsOf(prev).map((row, i) => (i === r ? { ...row, [c]: v } : row)))

  return (
    <div>
      <FieldLabel field={f} />
      <div className="overflow-x-auto rounded-lg border border-border">
        <table className="w-full min-w-[640px] text-sm">
          <thead className="bg-surface-2 text-left text-xs text-muted">
            <tr>
              <th className="w-8 px-2 py-2 font-medium">#</th>
              {cols.map((c) => (
                <th key={c.id} className="px-2 py-2 font-medium">
                  {c.label}
                  {c.required && <span className="text-danger">*</span>}
                </th>
              ))}
              {!readOnly && <th className="w-10" />}
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr>
                <td colSpan={cols.length + 1} className="px-2 py-3 text-center text-muted">
                  Satır yok
                </td>
              </tr>
            )}
            {rows.map((row, r) => (
              <tr key={r} className="border-t border-border align-top">
                <td className="px-2 py-2 text-muted tabular-nums">{r + 1}</td>
                {cols.map((c) => (
                  <td key={c.id} className="px-1.5 py-1.5">
                    {readOnly ? (
                      <span className="whitespace-pre-wrap">{row[c.id] || <Empty />}</span>
                    ) : (
                      <textarea
                        rows={2}
                        className={cx(inputCls, 'min-h-14 py-1.5')}
                        value={row[c.id] ?? ''}
                        maxLength={1000}
                        aria-label={`${r + 1}. satır ${c.label}`}
                        onChange={(e) => setCell(r, c.id, e.target.value)}
                      />
                    )}
                  </td>
                ))}
                {!readOnly && (
                  <td className="px-1 py-1.5">
                    <button type="button" className="rounded p-1.5 text-muted hover:bg-danger-soft hover:text-danger" aria-label={`${r + 1}. satırı sil`} onClick={() => onChange((prev) => rowsOf(prev).filter((_, i) => i !== r))}>
                      <Trash2 className="size-4" />
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {!readOnly && rows.length < (f.maxRows ?? 100) && (
        <Button type="button" size="sm" variant="secondary" className="mt-2" onClick={() => onChange((prev) => [...rowsOf(prev), {}])}>
          <Plus className="size-4" /> Satır ekle
        </Button>
      )}
      <FieldIssues issues={issues} />
    </div>
  )
}

function SignatureField({ field: f }: { field: FieldDef }) {
  const role = f.signerRole && f.signerRole in ROLE_LABELS ? ROLE_LABELS[f.signerRole as Role] : null
  return (
    <div className="rounded-lg border border-dashed border-border px-4 py-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="flex items-center gap-2 text-sm font-medium">
          <PenLine className="size-4 text-muted" />
          {f.label}
        </p>
        <div className="flex flex-wrap gap-1.5">
          {f.stage && <Badge>{STAGE_LABELS[f.stage] ?? f.stage}</Badge>}
          {role && role !== f.label && <Badge tone="info">{role}</Badge>}
        </div>
      </div>
      {f.statement && <p className="mt-2 text-xs leading-relaxed text-muted italic">“{f.statement}”</p>}
      <p className="mt-2 text-xs text-muted">İmza bekleniyor — onay aşamasında ilgili kişinin hesabından atılır.</p>
    </div>
  )
}
