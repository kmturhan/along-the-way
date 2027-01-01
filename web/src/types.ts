export interface Station {
  sourceId: string
  externalId: string
  operatorName: string
  city: string | null
  district: string | null
  latitude: number
  longitude: number
  providerName: string | null
  displayName: string
  externalIds: Record<string, string | null>
  providerMetadata: Record<string, unknown>
}

export interface StationResponse {
  sourceId: string
  fetchedAtUtc: string
  expectedStationCount: number | null
  actualStationCount: number
  matchesExpectedCount: boolean | null
  stations: Station[]
}

export interface SourceStatus {
  sourceId: string
  state: 'running' | 'succeeded' | 'failed' | string
  lastAttemptUtc: string | null
  lastSuccessUtc: string | null
  lastStationCount: number | null
  lastErrorType: string | null
  lastHttpStatusCode: number | null
}
