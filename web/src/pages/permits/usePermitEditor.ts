import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import { applyFieldUpdate, type FieldUpdate } from '@/components/form/FormRenderer'
import { api, ApiError, errorMessage } from '@/lib/api'
import type { FormData } from '@/lib/forms'
import type { PermitDetail } from '@/lib/types'

export type SaveState = 'saved' | 'pending' | 'saving' | 'error'

export interface HeaderBody {
  title: string
  workDate: string
  startTime: string
  endTime: string
  memberIds: string[]
  leaderId: string | null
}

/**
 * Kart düzenleyicinin durumu: formlar yerelde düzenlenir, kısa bir beklemeden sonra sırayla kaydedilir.
 * Her kayıt sunucunun son gördüğü belge sürümüyle (revision) gönderilir; çakışmada son hâl yeniden yüklenir.
 * Kaydedilmemiş yerel değişiklikler, sunucudan gelen yanıtla ezilmez.
 */
export function usePermitEditor(initial: PermitDetail) {
  const qc = useQueryClient()
  const [detail, setDetail] = useState(initial)
  const [drafts, setDrafts] = useState<Record<string, FormData>>(() => Object.fromEntries(initial.forms.map((f) => [f.id, f.data])))
  const [state, setState] = useState<SaveState>('saved')
  const [error, setError] = useState<string | null>(null)

  const revision = useRef(initial.revision)
  const draftsRef = useRef(drafts)
  const chain = useRef<Promise<unknown>>(Promise.resolve())
  const edits = useRef<Record<string, number>>({})
  const dirty = useRef(new Set<string>())
  const timers = useRef<Record<string, ReturnType<typeof setTimeout>>>({})

  const apply = useCallback(
    (d: PermitDetail, keepDirty = true) => {
      revision.current = d.revision
      const next: Record<string, FormData> = {}
      for (const f of d.forms) next[f.id] = keepDirty && dirty.current.has(f.id) && draftsRef.current[f.id] ? draftsRef.current[f.id]! : f.data
      for (const id of [...dirty.current]) if (!(id in next)) dirty.current.delete(id)
      draftsRef.current = next
      setDrafts(next)
      setDetail(d)
      qc.setQueryData(['permit', d.id], d)
    },
    [qc],
  )

  const enqueue = useCallback(
    (task: () => Promise<PermitDetail>) => {
      const run = chain.current.then(async () => {
        setState('saving')
        try {
          apply(await task())
          setError(null)
          setState(dirty.current.size ? 'pending' : 'saved')
        } catch (e) {
          if (e instanceof ApiError && e.code === 'stale_revision') {
            for (const t of Object.values(timers.current)) clearTimeout(t)
            dirty.current.clear()
            try {
              apply(await api.get<PermitDetail>(`/api/permits/${initial.id}`), false)
            } catch {
              /* yeniden yükleme de başarısızsa hata mesajı yeterli */
            }
            setError(e.message)
            setState('saved')
          } else {
            setError(errorMessage(e))
            setState('error')
          }
          throw e
        }
      })
      chain.current = run.catch(() => undefined)
      return run
    },
    [apply, initial.id],
  )

  const saveForm = useCallback(
    (formId: string) =>
      enqueue(async () => {
        const count = edits.current[formId]
        const data = draftsRef.current[formId]
        const d = await api.put<PermitDetail>(`/api/permits/${initial.id}/forms/${formId}`, { revision: revision.current, data })
        if (edits.current[formId] === count) dirty.current.delete(formId)
        return d
      }).catch(() => undefined),
    [enqueue, initial.id],
  )

  /** Alan güncellemesi her zaman en güncel yerel veriye uygulanır (art arda hızlı değişiklikler kaybolmaz). */
  const changeForm = useCallback(
    (formId: string, fieldId: string, update: FieldUpdate) => {
      const data = applyFieldUpdate(draftsRef.current[formId] ?? {}, fieldId, update)
      draftsRef.current = { ...draftsRef.current, [formId]: data }
      setDrafts(draftsRef.current)
      edits.current[formId] = (edits.current[formId] ?? 0) + 1
      dirty.current.add(formId)
      setState('pending')
      clearTimeout(timers.current[formId])
      timers.current[formId] = setTimeout(() => saveForm(formId), 800)
    },
    [saveForm],
  )

  /** Bekleyen tüm kayıtları hemen gönderir ve bitmelerini bekler. */
  const flush = useCallback(async () => {
    for (const [formId, t] of Object.entries(timers.current)) {
      clearTimeout(t)
      delete timers.current[formId]
      if (dirty.current.has(formId)) void saveForm(formId)
    }
    await chain.current
    return dirty.current.size === 0
  }, [saveForm])

  const updateHeader = useCallback(
    (body: HeaderBody) => enqueue(() => api.put<PermitDetail>(`/api/permits/${initial.id}`, { ...body, revision: revision.current })),
    [enqueue, initial.id],
  )

  const cancel = useCallback(
    () => enqueue(() => api.post<PermitDetail>(`/api/permits/${initial.id}/cancel`, { revision: revision.current })),
    [enqueue, initial.id],
  )

  // Sayfadan ayrılırken kaydedilmemiş değişiklik varsa tarayıcı uyarsın; uygulama içi geçişte kaydı tetikle.
  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => {
      if (dirty.current.size) e.preventDefault()
    }
    window.addEventListener('beforeunload', warn)
    return () => {
      window.removeEventListener('beforeunload', warn)
      void flush()
    }
  }, [flush])

  return { detail, drafts, state, error, setError, changeForm, flush, updateHeader, cancel }
}
