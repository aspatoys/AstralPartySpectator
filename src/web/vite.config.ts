import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

const apiPaths = ['/ui/config', '/status', '/query']

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', '')
  const target = env.VITE_API_TARGET || 'https://astralpartycards.hiynet.com'

  return {
    plugins: [react(), tailwindcss()],
    server: {
      host: '0.0.0.0',
      proxy: Object.fromEntries(
        apiPaths.map(path => [
          path,
          {
            target,
            changeOrigin: true,
            secure: false
          }
        ])
      )
    }
  }
})
