/** Sunucunun ProblemDetails yanıtından üretilen hata. `code` makine tarafından okunur. */
export class ApiError extends Error {
  readonly status: number
  readonly code: string | null

  constructor(status: number, message: string, code: string | null) {
    super(message)
    this.status = status
    this.code = code
  }
}

const FALLBACK: Record<number, string> = {
  401: 'Oturumunuz kapanmış. Lütfen tekrar giriş yapın.',
  403: 'Bu işlem için yetkiniz yok.',
  404: 'Kayıt bulunamadı.',
  429: 'Çok fazla deneme yapıldı. Bir dakika sonra tekrar deneyin.',
  500: 'Sunucuda beklenmeyen bir hata oluştu.',
  502: 'Sunucuya ulaşılamıyor.',
  503: 'Sunucu şu anda hizmet veremiyor.',
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  let res: Response
  try {
    res = await fetch(url, {
      method,
      credentials: 'same-origin',
      headers: body === undefined ? { Accept: 'application/json' } : { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, 'Sunucuya bağlanılamadı. Ağ bağlantınızı kontrol edin.', 'network')
  }

  if (res.ok) {
    if (res.status === 204 || res.headers.get('content-length') === '0') return undefined as T
    const text = await res.text()
    return (text ? JSON.parse(text) : undefined) as T
  }

  let title: string | null = null
  let code: string | null = null
  try {
    const problem = await res.json()
    title = typeof problem?.title === 'string' ? problem.title : null
    code = typeof problem?.code === 'string' ? problem.code : null
  } catch {
    /* gövde JSON değil */
  }
  // Uygulamanın kendi hataları `code` taşır ve Türkçe başlıklıdır; çerçevenin İngilizce
  // varsayılan başlıkları yerine durum koduna göre Türkçe karşılık gösterilir.
  const message = (code && title) || FALLBACK[res.status] || `İstek başarısız oldu (${res.status}).`
  throw new ApiError(res.status, message, code)
}

export const api = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T = void>(url: string, body: unknown = {}) => request<T>('POST', url, body),
  put: <T = void>(url: string, body: unknown) => request<T>('PUT', url, body),
}

export function errorMessage(e: unknown): string {
  if (e instanceof ApiError) return e.message
  if (e instanceof Error) return e.message
  return 'Beklenmeyen bir hata oluştu.'
}
