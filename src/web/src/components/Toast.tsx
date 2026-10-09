import React from 'react'

interface ToastProps {
  message: string | null
}

export function Toast({ message }: ToastProps) {
  if (!message) return null

  return (
    <div className="fixed bottom-6 right-6 z-50 pointer-events-none">
      <div className="flex items-center gap-2 px-4 py-2.5 rounded-xl bg-slate-900/95 border border-cyan-400/50 text-cyan-200 text-xs font-semibold shadow-2xl backdrop-blur-md animate-bounce-short">
        <span className="text-cyan-400">✨</span>
        <span>{message}</span>
      </div>
    </div>
  )
}
