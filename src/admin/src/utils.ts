export const ROOT = ''

export const number = new Intl.NumberFormat('zh-CN')

export const dateTime = (value: string | null | undefined): string => {
  if (!value) return '暂无记录'
  const parsed = Date.parse(value)
  if (Number.isNaN(parsed)) return '暂无记录'
  return new Date(parsed).toLocaleString('zh-CN', { hour12: false })
}

export const timeAgo = (value: string | null | undefined): string => {
  if (!value) return ''
  const parsed = Date.parse(value)
  if (Number.isNaN(parsed)) return ''
  const diff = Math.floor((Date.now() - parsed) / 1000)
  if (diff < 5) return '刚刚'
  if (diff < 60) return `${diff} 秒前`
  if (diff < 3600) return `${Math.floor(diff / 60)} 分钟前`
  if (diff < 86400) return `${Math.floor(diff / 3600)} 小时前`
  return `${Math.floor(diff / 86400)} 天前`
}

export const duration = (seconds: number): string => {
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor((seconds % 86400) / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  return `${days ? `${days}天 ` : ''}${hours}小时 ${minutes}分`
}

export const percent = (part: number, total: number): string =>
  total ? `${((part / total) * 100).toFixed(1)}%` : '0%'

export const statusTone = (status: number): string =>
  status >= 500
    ? 'tone-error'
    : status === 429
    ? 'tone-warning'
    : status >= 400
    ? 'tone-caution'
    : status >= 300
    ? 'tone-info'
    : 'tone-success'

export const clientBadge = (agent: string) => {
  if (!agent) return { label: '未知', tone: 'badge-muted' }
  if (/AstralParty\.Toys|HandViewerMod/i.test(agent)) return { label: 'Toys Mod (受信任)', tone: 'badge-special' }
  if (/Edg(?:e|A|iOS)?\//i.test(agent)) return { label: 'Edge', tone: 'badge-primary' }
  if (/Chrome\/|CriOS\//i.test(agent)) return { label: 'Chrome', tone: 'badge-primary' }
  if (/Firefox\/|FxiOS\//i.test(agent)) return { label: 'Firefox', tone: 'badge-primary' }
  if (/Safari\//i.test(agent)) return { label: 'Safari', tone: 'badge-primary' }
  if (/curl\//i.test(agent)) return { label: 'curl', tone: 'badge-warning' }
  if (/python|requests|aiohttp|httpx/i.test(agent)) return { label: 'Python 脚本', tone: 'badge-warning' }
  if (/(?:bot|crawler|spider)/i.test(agent)) return { label: '网络爬虫', tone: 'badge-danger' }
  return { label: agent.split(/[\s/]/)[0] || '客户端', tone: 'badge-muted' }
}

export const severityTone = (severity: 'high' | 'medium' | 'low') => {
  if (severity === 'high') return { label: '高危拦截', cls: 'badge-danger' }
  if (severity === 'medium') return { label: '中危拦截', cls: 'badge-warning' }
  return { label: '低危审计', cls: 'badge-muted' }
}

export const formatCategory = (cat: string) => {
  const map: Record<string, string> = {
    waf_attack: 'WAF 攻击防御',
    malicious_ua: '恶意扫描器拦截',
    ip_blocked: 'IP 黑名单拦截',
    auto_jail: '限流小黑屋惩罚',
    rate_limit: '速率超限拦截',
    admin_access: '管理端越界拦截',
    login_failed: '管理员密码错误'
  }
  return map[cat] || cat
}
