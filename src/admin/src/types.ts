export type Count = { key: string; count: number }

export type Entry = {
  time: string
  ip: string
  method: string
  path: string
  status: number
  userAgent: string
  external: boolean
  content?: string
}

export type Snapshot = {
  startedUtc: string
  firstSeenUtc: string | null
  uptimeSeconds: number
  persisted: boolean
  statsFile?: string | null
  totalRequests: number
  externalRequests: number
  lanRequests: number
  uniqueIps: number
  uniqueUserAgents: number
  byPath: Count[]
  byIp: Count[]
  byUserAgent: Count[]
  byStatus: Count[]
  byDay: Count[]
  byHour: Count[]
  recent: Entry[]
}

export type SecuritySnapshot = {
  publicPort: number
  adminPort: number
  portsSeparated: boolean
  rateLimitEnabled: boolean
  rateLimitPerMinute: number
  autoJailEnabled: boolean
  autoJailMinutes: number
  autoJailThreshold: number
  uaFilterEnabled: boolean
  blockEmptyUa: boolean
  wafAttackDetectionEnabled: boolean
  adminLanOnly: boolean
  trustedClients: string[]
  blockedUaCount: number
  rateLimitedCount: number
  autoJailCount: number
  blacklistBlockedCount: number
  wafBlockedCount: number
  adminLanBlockedCount: number
  activeRateLimitedIps: number
  activeBlacklistedCount: number
  activeJailedCount: number
  activeWhitelistedCount: number
  activeLoginBlockedCount: number
}

export type SecurityIncident = {
  time: string
  category: string
  severity: 'high' | 'medium' | 'low'
  reason: string
  ip: string
  external: boolean
  method: string
  path: string
  userAgent: string
  detail: string
}

export type BlacklistBan = {
  ip: string
  reason: string
  addedUtc: string
  expiresUtc: string | null
  hitCount: number
  isPermanent: boolean
}

export type JailedBan = {
  ip: string
  reason: string
  expiresUtc: string
  remainingSeconds: number
}

export type LoginLockedBan = {
  ip: string
  failures: number
  lastAttemptUtc: string
}

export type ActiveBansResponse = {
  blacklist: BlacklistBan[]
  jailed: JailedBan[]
  loginLocked: LoginLockedBan[]
}

export type WhitelistItem = {
  ip: string
  note: string
  addedUtc: string
}

export type SortKey = keyof Entry
export type Source = 'all' | 'lan' | 'external'
export type Tab = 'overview' | 'accounts' | 'requests' | 'security' | 'clients' | 'endpoints'

export type AccountStatus = {
  id: string
  label: string
  enabled: boolean
  hasCredentials: boolean
  host: string | null
  port: number | null
  clientVersion: string | null
  capturedUtc: string | null
  createdUtc: string
  lastTestUtc: string | null
  lastSuccessUtc: string | null
  lastFailureUtc: string | null
  cooldownUntilUtc: string | null
  lastError: string | null
  successCount: number
  failureCount: number
  kickCount: number
  consecutiveFailures: number
  inFlight: number
  isAvailable: boolean
  acceptedVersion1: number
  acceptedVersion2: number
  serverVersion1: number
  serverVersion2: number
}
export type AccountListResponse = { accounts: AccountStatus[]; total: number; available: number }
export type OverviewResponse = { stats: Snapshot; security: SecuritySnapshot; pool: { totalAccounts: number; availableAccounts: number; accounts: AccountStatus[] }; serverTimeUtc: string }
export type SecuritySubTab = 'policies' | 'bans' | 'whitelist' | 'incidents'

export type RequestPage = {
  total: number
  page: number
  pageSize: number
  rows: Entry[]
  searchableTotal?: number
  historyStartsUtc?: string | null
  limitation?: string | null
}
