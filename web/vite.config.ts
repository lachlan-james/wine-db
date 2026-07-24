import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Builds straight into the API's wwwroot so `dotnet run` serves the SPA — one process, no
// separate static host. In dev, Vite proxies /api to the API so the app is same-origin either way.
export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../src/WineDb.Api/wwwroot',
    emptyOutDir: true,
  },
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://localhost:5180',
    },
  },
})
