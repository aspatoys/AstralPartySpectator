import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

const apiPaths = ['/ui/config', '/status', '/login', '/watch', '/leave', '/state', '/focus']

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', '')
  return {
    plugins: [react(), tailwindcss()],
    server: {
      host: '0.0.0.0',
      proxy: Object.fromEntries(apiPaths.map(path => [path, env.VITE_API_TARGET || 'http://127.0.0.1:18743']))
    }
  }
})
