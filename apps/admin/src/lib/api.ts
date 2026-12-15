export interface AnalyticsKpiSummary {
  totalRequests: number;
  totalQueries: number;
  successQueries: number;
  cacheHits: number;
  errorRequests: number;
  blockedRequests: number;
  rateLimitedRequests: number;
  uniqueIps: number;
  uniqueWatchCodes: number;
  successRate: number;
  cacheHitRate: number;
  avgQueryMs: number;
  p50QueryMs: number;
  p95QueryMs: number;
}

export interface TimeBucketPoint {
  bucket: string;
  requests: number;
  queries: number;
  successQueries: number;
  cacheHits: number;
  errors: number;
  avgDurationMs: number;
}

export interface LabelCountItem {
  label: string;
  count: number;
}

export interface ClientVersionStatsItem {
  client: string;
  version: string;
  requests: number;
  queries: number;
  uniqueIps: number;
  lastSeenUtc: string;
}

export interface TopIpItem {
  ip: string;
  requests: number;
  queries: number;
  errors: number;
  uniqueWatchCodes: number;
  latestClient: string;
  lastSeenUtc: string;
}

export interface TopWatchCodeItem {
  watchCode: string;
  queries: number;
  cacheHits: number;
  uniqueIps: number;
  lastSeenUtc: string;
}

export interface ErrorProbeItem {
  target: string;
  count: number;
  topStatusCode: number;
  lastSeenUtc: string;
}

export interface AnalyticsHealth {
  writerEnabled: boolean;
  queueCapacity: number;
  queuePending: number;
  droppedCount: number;
  writeFailures: number;
  retentionDays: number;
  totalStoredRows: number;
  databaseBytes: number;
}

export interface AnalyticsOverview {
  range: string;
  granularity: string;
  fromUtc: string;
  toUtc: string;
  kpi: AnalyticsKpiSummary;
  series: TimeBucketPoint[];
  statusDistribution: LabelCountItem[];
  resultCategories: LabelCountItem[];
  clientVersions: ClientVersionStatsItem[];
  topIps: TopIpItem[];
  topWatchCodes: TopWatchCodeItem[];
  probePaths: ErrorProbeItem[];
  probeIps: ErrorProbeItem[];
  health: AnalyticsHealth;
}

export interface AnalyticsRequestItem {
  id: number;
  timestampUtc: string;
  clientIp: string;
  remoteIp: string;
  method: string;
  path: string;
  statusCode: number;
  durationMs: number;
  kind: string;
  resultCategory: string;
  watchCode: string | null;
  clientName: string;
  clientVersion: string;
  userAgent: string;
  serverErrorCode: number | null;
}

export interface AnalyticsRequestPage {
  items: AnalyticsRequestItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface AccountStatus {
  id: string;
  label: string;
  enabled: boolean;
  hasCredentials: boolean;
  host: string | null;
  port: number | null;
  clientVersion: string | null;
  capturedUtc: string | null;
  createdUtc: string;
  lastTestUtc: string | null;
  lastSuccessUtc: string | null;
  lastFailureUtc: string | null;
  cooldownUntilUtc: string | null;
  lastError: string | null;
  successCount: number;
  failureCount: number;
  kickCount: number;
  consecutiveFailures: number;
  inFlight: number;
  keepAliveConnected: boolean;
  acceptedVersion1: number;
  acceptedVersion2: number;
  serverVersion1: number;
  serverVersion2: number;
  isAvailable: boolean;
  region?: "china" | "abroad" | string | null;
  tokenExpiresUtc?: string | null;
  tokenExpired?: boolean;
}

export interface AccountPoolSummary {
  totalAccounts: number;
  availableAccounts: number;
  keepAliveEnabled: boolean;
  keepAliveIdleSeconds: number;
  observedServerVersion1: number;
  observedServerVersion2: number;
  accounts: AccountStatus[];
}

export interface AccountTestResult {
  ok: boolean;
  message: string;
  error: string | null;
  durationMs: number;
  account: AccountStatus | null;
}

export interface EndpointSwitch {
  key: string;
  method: string;
  path: string;
  label: string;
  group: string;
  enabled: boolean;
  statusCode: number;
  message: string;
  updatedUtc: string;
}

export interface ClientPolicy {
  client: string;
  version: string;
  blocked: boolean;
  rateLimitPerMinute: number | null;
  upgradeMessage: string | null;
  latestVersion: string | null;
  upgradeUrl: string | null;
  updatedUtc: string;
}

export interface SecurityConfig {
  rateLimitEnabled: boolean;
  rateLimitPerMinute: number;
  blockEmptyUa: boolean;
  uaFilterEnabled: boolean;
  keepAliveEnabledOverride: boolean | null;
  keepAliveIdleSecondsOverride: number | null;
  effectiveKeepAliveEnabled: boolean;
  effectiveKeepAliveIdleSeconds: number;
  updatedUtc: string;
}

export interface IpRule {
  ip: string;
  kind: "ban" | "allow";
  reason: string;
  createdUtc: string;
  expiresUtc: string | null;
  hitCount: number;
}

export interface SystemOverview {
  admin: {
    service: string;
    version: string;
    framework: string;
    os: string;
    startedAtUtc: string;
    uptimeSeconds: number;
    timestampUtc: string;
  };
  publicApi: {
    service: string;
    version: string;
    framework: string;
    os: string;
    startedAtUtc: string;
    uptimeSeconds: number;
    protocolLoaded: boolean;
    protocolAssemblyVersion: string | null;
    protocolMvid: string | null;
    cardCount: number;
    heroCount: number;
    keepAliveEnabled: boolean;
    keepAliveIdleSeconds: number;
    activeKeepAliveSessions: number;
    availableAccounts: number;
    totalAccounts: number;
    observedServerVersion1: number;
    observedServerVersion2: number;
  } | null;
  publicApiOnline: boolean;
  analytics: AnalyticsHealth;
}

async function apiFetch<T>(url: string, init?: RequestInit): Promise<T> {
  const res = await fetch(url, { cache: "no-store", ...init });
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    const detail = body?.detail || body?.message || body?.title || `HTTP ${res.status}`;
    throw new Error(detail);
  }
  return (await res.json()) as T;
}

export const adminApi = {
  getSystem: () => apiFetch<SystemOverview>("/api/admin/system"),
  getAnalyticsOverview: (range: string) =>
    apiFetch<AnalyticsOverview>(`/api/admin/analytics/overview?range=${encodeURIComponent(range)}`),
  getRequests: (params: Record<string, string | number | undefined>) => {
    const qs = new URLSearchParams();
    for (const [k, v] of Object.entries(params)) {
      if (v !== undefined && v !== "") qs.set(k, String(v));
    }
    return apiFetch<AnalyticsRequestPage>(`/api/admin/analytics/requests?${qs.toString()}`);
  },
  exportRequestsUrl: (params: Record<string, string | number | undefined>) => {
    const qs = new URLSearchParams();
    for (const [k, v] of Object.entries(params)) {
      if (v !== undefined && v !== "") qs.set(k, String(v));
    }
    return `/api/admin/analytics/requests/export?${qs.toString()}`;
  },

  getAccounts: () => apiFetch<AccountPoolSummary>("/api/admin/accounts"),
  createAccount: (id: string, label: string) =>
    apiFetch("/api/admin/accounts", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ id, label }),
    }),
  updateAccount: (id: string, payload: { label?: string; enabled?: boolean }) =>
    apiFetch(`/api/admin/accounts/${encodeURIComponent(id)}`, {
      method: "PATCH",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    }),
  deleteAccount: (id: string) =>
    apiFetch(`/api/admin/accounts/${encodeURIComponent(id)}`, { method: "DELETE" }),
  uploadAccountCredentials: (id: string, formData: FormData) =>
    apiFetch(`/api/admin/accounts/${encodeURIComponent(id)}/credentials`, {
      method: "POST",
      body: formData,
    }),
  syncResourceVersion: (id: string, version1: number, version2: number) =>
    apiFetch(`/api/admin/accounts/${encodeURIComponent(id)}/resource-version`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ version1, version2 }),
    }),
  testAccount: (id: string) =>
    apiFetch<AccountTestResult>(`/api/admin/accounts/${encodeURIComponent(id)}/test`, {
      method: "POST",
    }),

  getEndpoints: () => apiFetch<EndpointSwitch[]>("/api/admin/policies/endpoints"),
  updateEndpoint: (key: string, payload: { enabled: boolean; statusCode: number; message: string }) =>
    apiFetch<EndpointSwitch>(`/api/admin/policies/endpoints/${encodeURIComponent(key)}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    }),

  getClientPolicies: () => apiFetch<ClientPolicy[]>("/api/admin/policies/clients"),
  upsertClientPolicy: (payload: Omit<ClientPolicy, "updatedUtc">) =>
    apiFetch<ClientPolicy>("/api/admin/policies/clients", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    }),
  removeClientPolicy: (client: string, version: string) =>
    apiFetch("/api/admin/policies/clients", {
      method: "DELETE",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ client, version }),
    }),

  getSecurity: () => apiFetch<SecurityConfig>("/api/admin/security"),
  updateSecurity: (payload: {
    rateLimitEnabled: boolean;
    rateLimitPerMinute: number;
    blockEmptyUa: boolean;
    uaFilterEnabled: boolean;
    keepAliveEnabledOverride: boolean | null;
    keepAliveIdleSecondsOverride: number | null;
  }) =>
    apiFetch<SecurityConfig>("/api/admin/security", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    }),
  getIpRules: () => apiFetch<IpRule[]>("/api/admin/security/ip-rules"),
  upsertIpRule: (payload: { ip: string; kind: "ban" | "allow"; reason?: string; durationHours?: number | null }) =>
    apiFetch<IpRule>("/api/admin/security/ip-rules", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    }),
  removeIpRule: (ip: string) =>
    apiFetch(`/api/admin/security/ip-rules/${encodeURIComponent(ip)}`, { method: "DELETE" }),
};

export const RESULT_LABELS: Record<string, string> = {
  ok: "官方成功",
  cache_hit: "命中缓存",
  room_invalid: "房间无效/结束",
  unsupported_mode: "非 PVE 房间",
  rate_limited: "触发限流",
  busy: "队列繁忙",
  account_error: "账号不可用",
  version_mismatch: "资源版本滞后",
  blocked: "策略拦截",
  disabled: "接口已关闭",
  timeout: "查询超时",
  bad_request: "参数错误",
  not_found: "404 探测",
  error: "其他异常",
};

export const KIND_LABELS: Record<string, string> = {
  query: "查手牌",
  page: "网页",
  docs: "文档",
  system: "状态",
  ops: "运维",
  asset: "资源",
  unknown: "未知",
};
