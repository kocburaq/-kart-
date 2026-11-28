import { QueryClient, QueryClientProvider, QueryCache, MutationCache } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import App from './App'
import { ApiError } from './lib/api'
import { AuthProvider, ME_KEY } from './lib/auth'
import './index.css'

// Oturum sunucuda sona erdiyse (şifre/rol değişimi, askıya alma) kullanıcıyı giriş ekranına düşür.
const onError = (error: unknown) => {
  if (error instanceof ApiError && (error.status === 401 || error.code === 'password_change_required')) {
    queryClient.invalidateQueries({ queryKey: ME_KEY })
  }
}

const queryClient: QueryClient = new QueryClient({
  queryCache: new QueryCache({ onError }),
  mutationCache: new MutationCache({ onError }),
  defaultOptions: {
    queries: {
      retry: (count, error) => !(error instanceof ApiError && error.status >= 400 && error.status < 500) && count < 2,
      refetchOnWindowFocus: true,
    },
  },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <App />
      </AuthProvider>
    </QueryClientProvider>
  </StrictMode>,
)
