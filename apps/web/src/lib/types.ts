export interface HandCard {
  cardUid: number;
  cardId: number;
  purifyNum?: number;
  isTemp?: boolean;
  battleCost: number;
  name?: string | null;
  description?: string | null;
  baseCost?: number | null;
}

export interface PlayerHand {
  playerId: string;
  slot: number;
  nick?: string | null;
  heroId?: number | null;
  heroName?: string | null;
  hp?: number | null;
  maxHp?: number | null;
  gold?: number | null;
  attack?: number | null;
  defense?: number | null;
  handKnown: boolean;
  handCount?: number | null;
  handReason?: string | null;
  cards: HandCard[];
}

export interface SpectatorSnapshot {
  mode: string;
  officialSpectating: boolean;
  status: string;
  reason?: string | null;
  sampledUtc: string;
  roomId: string;
  playerId: string;
  handCount?: number | null;
  cards: HandCard[];
  players: PlayerHand[];
}

export interface PublicSystemStatus {
  service: string;
  version: string;
  ready: boolean;
  availableAccounts: number;
  totalAccounts: number;
  keepAliveEnabled: boolean;
  uptimeSeconds: number;
  timestampUtc: string;
}

export interface QueryErrorPayload {
  error: string;
  message: string;
  serverError?: number;
  serverMessage?: string;
}
