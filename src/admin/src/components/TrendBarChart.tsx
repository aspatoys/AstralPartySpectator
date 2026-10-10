import React from 'react'
import { Count } from '../types'
import { number } from '../utils'

export function TrendBarChart({ values }: { values: Count[] }) {
  if (values.length === 0) return <div className="chart-empty">暂无小时走势数据</div>
  const max = Math.max(1, ...values.map(v => v.count))

  return (
    <div className="bar-chart-container">
      <div className="bars-flex">
        {values.map(v => {
          const heightPct = (v.count / max) * 100
          const timeLabel = v.key.length >= 13 ? v.key.slice(11) : v.key
          return (
            <div key={v.key} className="bar-col" title={`${v.key}: ${number.format(v.count)} 次请求`}>
              <div className="bar-track">
                <div className="bar-inner" style={{ height: `${Math.max(4, heightPct)}%` }}>
                  {v.count > 0 && <span className="bar-tooltip">{number.format(v.count)}</span>}
                </div>
              </div>
              <span className="bar-x-label">{timeLabel}</span>
            </div>
          )
        })}
      </div>
    </div>
  )
}
