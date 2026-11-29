import { Eraser } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { cx } from './ui'

/**
 * Parmak, kalem veya fareyle imza çizimi. PNG olarak dışa verir.
 * Not: çizim imzası hukuken doğrulanmış elektronik imza değildir; kimlik, imzalayanın kendi oturumundan gelir.
 */
export function SignaturePad({ onChange, label = 'İmza' }: { onChange: (dataUrl: string | null) => void; label?: string }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const drawing = useRef(false)
  const last = useRef<{ x: number; y: number } | null>(null)
  const [empty, setEmpty] = useState(true)

  useEffect(() => {
    const c = canvas.current!
    const ratio = window.devicePixelRatio || 1
    const rect = c.getBoundingClientRect()
    c.width = Math.round(rect.width * ratio)
    c.height = Math.round(rect.height * ratio)
    const ctx = c.getContext('2d')!
    ctx.scale(ratio, ratio)
    ctx.lineWidth = 2.2
    ctx.lineCap = 'round'
    ctx.lineJoin = 'round'
    ctx.strokeStyle = '#1c1410'
  }, [])

  const point = (e: React.PointerEvent) => {
    const r = canvas.current!.getBoundingClientRect()
    return { x: e.clientX - r.left, y: e.clientY - r.top }
  }

  function down(e: React.PointerEvent) {
    e.preventDefault()
    canvas.current!.setPointerCapture(e.pointerId)
    drawing.current = true
    last.current = point(e)
  }

  function move(e: React.PointerEvent) {
    if (!drawing.current || !last.current) return
    const ctx = canvas.current!.getContext('2d')!
    const p = point(e)
    ctx.beginPath()
    ctx.moveTo(last.current.x, last.current.y)
    ctx.lineTo(p.x, p.y)
    ctx.stroke()
    last.current = p
    if (empty) setEmpty(false)
  }

  function up() {
    if (!drawing.current) return
    drawing.current = false
    last.current = null
    if (!empty) onChange(canvas.current!.toDataURL('image/png'))
  }

  function clear() {
    const c = canvas.current!
    c.getContext('2d')!.clearRect(0, 0, c.width, c.height)
    setEmpty(true)
    onChange(null)
  }

  return (
    <div>
      <div className="mb-1.5 flex items-center justify-between">
        <span className="text-sm font-medium">
          {label}
          <span className="ml-0.5 text-danger">*</span>
        </span>
        <button type="button" onClick={clear} className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-xs text-muted hover:bg-surface-2">
          <Eraser className="size-3.5" /> Temizle
        </button>
      </div>
      <div className="relative">
        <canvas
          ref={canvas}
          className={cx('h-32 w-full touch-none rounded-lg border bg-white', empty ? 'border-dashed border-border' : 'border-accent')}
          onPointerDown={down}
          onPointerMove={move}
          onPointerUp={up}
          onPointerLeave={up}
          aria-label={`${label} alanı`}
          role="img"
        />
        {empty && <span className="pointer-events-none absolute inset-0 grid place-items-center text-sm text-neutral-400">Buraya imzanızı çizin</span>}
      </div>
    </div>
  )
}
