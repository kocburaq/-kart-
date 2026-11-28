import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { fileURLToPath } from 'node:url'
import { defineConfig } from 'vite'

// API, docker compose içinde 127.0.0.1:5080 üzerinden yayınlanır.
// Aynı kökenden (same-origin) proxy, oturum çerezinin SameSite=Strict ile çalışmasını sağlar.
const apiTarget = process.env.ISG_API_URL ?? 'http://127.0.0.1:5080'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    host: '127.0.0.1',
    port: 5173,
    proxy: {
      '/api': apiTarget,
      '/health': apiTarget,
    },
  },
})
