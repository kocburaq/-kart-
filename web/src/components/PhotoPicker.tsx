import { Camera, X } from 'lucide-react'
import { useState } from 'react'
import { cx } from './ui'

const MAX_SIDE = 1600

/** Fotoğrafı tarayıcıda küçültüp JPEG'e çevirir (yükleme boyutunu düşürür, EXIF konumu da atılmış olur). */
async function shrink(file: File): Promise<string> {
  const bitmap = await createImageBitmap(file)
  const scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height))
  const canvas = document.createElement('canvas')
  canvas.width = Math.round(bitmap.width * scale)
  canvas.height = Math.round(bitmap.height * scale)
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
  bitmap.close()
  return canvas.toDataURL('image/jpeg', 0.82)
}

/** Sahada çekilecek 1–3 fotoğraf. Telefonda doğrudan kamerayı açar. */
export function PhotoPicker({
  value,
  onChange,
  min = 1,
  max = 3,
  label = 'Saha fotoğrafları',
}: {
  value: string[]
  onChange: (photos: string[]) => void
  min?: number
  max?: number
  label?: string
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function add(files: FileList | null) {
    if (!files?.length) return
    setBusy(true)
    setError(null)
    try {
      const next = [...value]
      for (const f of Array.from(files)) {
        if (next.length >= max) break
        if (!f.type.startsWith('image/')) continue
        next.push(await shrink(f))
      }
      onChange(next)
    } catch {
      setError('Fotoğraf okunamadı. JPEG veya PNG deneyin.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div>
      <p className="mb-1.5 text-sm font-medium">
        {label}
        {min > 0 && <span className="ml-0.5 text-danger">*</span>}
        <span className="ml-2 text-xs font-normal text-muted">
          {min > 0 ? `${min}–${max} adet` : `en fazla ${max}`}; her onaylayan kendi fotoğrafını çeker
        </span>
      </p>
      <div className="flex flex-wrap gap-2">
        {value.map((src, i) => (
          <div key={i} className="relative">
            <img src={src} alt={`Fotoğraf ${i + 1}`} className="size-20 rounded-lg border border-border object-cover" />
            <button
              type="button"
              onClick={() => onChange(value.filter((_, j) => j !== i))}
              className="absolute -top-1.5 -right-1.5 rounded-full bg-danger p-0.5 text-white shadow"
              aria-label={`Fotoğraf ${i + 1}'i kaldır`}
            >
              <X className="size-3.5" />
            </button>
          </div>
        ))}
        {value.length < max && (
          <label
            className={cx(
              'grid size-20 cursor-pointer place-items-center rounded-lg border border-dashed border-border text-muted hover:border-accent hover:text-accent',
              busy && 'pointer-events-none opacity-50',
            )}
          >
            <span className="flex flex-col items-center gap-1 text-[11px]">
              <Camera className="size-5" />
              {busy ? 'İşleniyor…' : 'Ekle'}
            </span>
            <input type="file" accept="image/*" capture="environment" multiple className="sr-only" onChange={(e) => add(e.target.files).then(() => (e.target.value = ''))} />
          </label>
        )}
      </div>
      {error && <p className="mt-1 text-xs text-danger">{error}</p>}
    </div>
  )
}
