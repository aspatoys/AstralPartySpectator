import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  base: '/admin666999/',
  plugins: [react()],
  build: { outDir: 'dist' },
})
