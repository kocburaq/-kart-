import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Siren } from 'lucide-react'
import { useState } from 'react'
import { api, errorMessage } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { fmtDateTime } from '@/lib/format'
import type { Alarm } from '@/lib/types'
import { Alert, Button, Field, Modal, Textarea } from './ui'

/**
 * Acil durum alarmı: açıkken herkese kırmızı bant gösterilir. İSG uzmanı başlatır/bitirir.
 * Bu özellik fiziksel alarmın, PLC'nin veya tahliye prosedürünün yerine geçmez.
 */
export function AlarmBar() {
  const { hasRole } = useAuth()
  const qc = useQueryClient()
  const isHse = hasRole('HseSpecialist')
  const alarm = useQuery({ queryKey: ['alarm'], queryFn: () => api.get<Alarm>('/api/alarm'), refetchInterval: 15_000 })
  const [open, setOpen] = useState(false)
  const [text, setText] = useState('')

  const toggle = useMutation({
    mutationFn: () => (alarm.data?.active ? api.post('/api/alarm/end', { note: text }) : api.post('/api/alarm/start', { reason: text })),
    onSuccess: () => {
      setOpen(false)
      setText('')
      qc.invalidateQueries()
    },
  })

  const active = alarm.data?.active
  if (!active && !isHse) return null

  return (
    <>
      {active ? (
        <div role="alert" className="sticky top-0 z-30 flex flex-wrap items-center justify-center gap-x-4 gap-y-1 bg-danger px-4 py-2.5 text-center text-sm font-medium text-white print:hidden">
          <span className="flex items-center gap-2">
            <Siren className="size-5 animate-pulse" />
            ACİL DURUM ALARMI — tüm iş izinleri durduruldu. {alarm.data?.reason}
          </span>
          <span className="text-xs opacity-90">
            {alarm.data?.startedByName}, {fmtDateTime(alarm.data?.startedAt)}
          </span>
          {isHse && (
            <button type="button" onClick={() => setOpen(true)} className="rounded-md border border-white/60 px-2.5 py-1 text-xs hover:bg-white/15">
              Alarmı sonlandır
            </button>
          )}
        </div>
      ) : (
        <div className="flex justify-end px-4 pt-3 sm:px-6 print:hidden">
          <Button variant="danger" size="sm" onClick={() => setOpen(true)}>
            <Siren className="size-4" /> Acil durum alarmı
          </Button>
        </div>
      )}

      <Modal
        open={open}
        onClose={() => setOpen(false)}
        title={active ? 'Acil durum alarmını sonlandır' : 'Acil durum alarmı başlat'}
        footer={
          <>
            <Button variant="secondary" onClick={() => setOpen(false)}>
              Vazgeç
            </Button>
            <Button variant={active ? 'primary' : 'danger'} disabled={!active && !text.trim()} loading={toggle.isPending} onClick={() => toggle.mutate()}>
              {active ? 'Sonlandır' : 'Tüm izinleri durdur'}
            </Button>
          </>
        }
      >
        <div className="space-y-3 text-sm">
          {toggle.error && <Alert>{errorMessage(toggle.error)}</Alert>}
          {active ? (
            <p>Alarm bitince hiçbir izin kendiliğinden başlamaz. Her kart için alan sorumlusu ve İSG uzmanı ayrı ayrı kontrol edip imza ve fotoğrafla devam kararı verir.</p>
          ) : (
            <p>
              Aktif ve başlamayı bekleyen <strong>tüm iş izinleri</strong> hemen durdurulur; alarm sürdükçe yeni aktivasyon, uzatma ve yeniden başlatma kilitlenir. Fiziksel alarm ve tahliye
              prosedürünü ayrıca uygulayın.
            </p>
          )}
          <Field label={active ? 'Not' : 'Alarm nedeni'} required={!active}>
            {(id) => <Textarea id={id} value={text} onChange={(e) => setText(e.target.value)} maxLength={1000} />}
          </Field>
        </div>
      </Modal>
    </>
  )
}
