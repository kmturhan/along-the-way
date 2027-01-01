import { useCallback, useEffect, useMemo, useState } from 'react'
import { CircleMarker, MapContainer, Popup, TileLayer, useMap } from 'react-leaflet'
import { latLngBounds } from 'leaflet'
import type { LatLngExpression } from 'leaflet'
import type { SourceStatus, Station, StationResponse } from './types'

const turkeyCenter: LatLngExpression = [39.0, 35.0]

function formatDate(value: string | null) {
  if (!value) return 'Henüz yok'
  return new Intl.DateTimeFormat('tr-TR', {
    dateStyle: 'medium',
    timeStyle: 'short',
  }).format(new Date(value))
}

function MapFocus({ stations, station }: { stations: Station[]; station: Station | null }) {
  const map = useMap()
  useEffect(() => {
    if (station) {
      map.flyTo([station.latitude, station.longitude], Math.max(map.getZoom(), 10), { duration: 0.6 })
    } else if (stations.length > 0) {
      const bounds = latLngBounds(
        stations.map((value) => [value.latitude, value.longitude] as LatLngExpression),
      )
      map.fitBounds(bounds, { padding: [36, 36], maxZoom: 5.6 })
    }
  }, [map, station, stations])
  return null
}

function App() {
  const [data, setData] = useState<StationResponse | null>(null)
  const [status, setStatus] = useState<SourceStatus | null>(null)
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const refresh = useCallback(async (signal?: AbortSignal) => {
    setLoading(true)
    setError(null)
    try {
      const [stationResponse, statusResponse] = await Promise.all([
        fetch('/api/stations/tesla', { signal }),
        fetch('/api/stations/tesla/status', { signal }),
      ])
      if (!stationResponse.ok) {
        if (stationResponse.status === 503) throw new Error('Henüz kayıtlı istasyon verisi bulunamadı.')
        throw new Error(`İstasyon verisi alınamadı (HTTP ${stationResponse.status}).`)
      }
      const body = (await stationResponse.json()) as StationResponse
      if (!Array.isArray(body.stations)) throw new Error('API beklenmeyen bir veri döndürdü.')
      setData(body)
      if (statusResponse.ok) setStatus((await statusResponse.json()) as SourceStatus)
      else setStatus(null)
      setSelectedId((current) => current && body.stations.some((station) => station.externalId === current)
        ? current
        : null)
    } catch (cause) {
      if (cause instanceof DOMException && cause.name === 'AbortError') return
      setError(cause instanceof Error ? cause.message : 'Beklenmeyen bir hata oluştu.')
    } finally {
      if (!signal?.aborted) setLoading(false)
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void refresh(controller.signal)
    return () => controller.abort()
  }, [refresh])

  const stations = data?.stations ?? []
  const filteredStations = useMemo(() => {
    const needle = search.trim().toLocaleLowerCase('tr-TR')
    if (!needle) return stations
    return stations.filter((station) =>
      [station.displayName, station.city, station.district, station.operatorName]
        .filter(Boolean)
        .some((value) => value!.toLocaleLowerCase('tr-TR').includes(needle)),
    )
  }, [search, stations])
  const selectedStation = stations.find((station) => station.externalId === selectedId) ?? null
  const latestSourceIssue = !status || status.state === 'failed'

  return (
    <main className="app-shell">
      <header className="topbar">
        <a className="brand" href="/" aria-label="Along The Way ana sayfa">
          <span className="brand-mark"><span /></span>
          <span>along the way</span>
        </a>
        <div className="topbar-right">
          <span className="source-label"><span className={`status-dot ${latestSourceIssue ? 'warning' : ''}`} />
            Tesla Supercharger ağı</span>
          <button className="refresh-button" onClick={() => void refresh()} disabled={loading}>
            <span aria-hidden="true">↻</span> Yenile
          </button>
        </div>
      </header>

      <section className="intro">
        <div>
          <p className="eyebrow">YOLCULUĞUNU PLANLA</p>
          <h1>Şarj noktaları, <span>yolun üzerinde.</span></h1>
          <p className="intro-copy">Türkiye’deki Tesla Supercharger noktalarını haritada keşfet.</p>
        </div>
        <div className="data-meta">
          <span className="meta-label">Son veri güncellemesi</span>
          <strong>{formatDate(data?.fetchedAtUtc ?? null)}</strong>
          {latestSourceIssue && (
            <span className="source-warning">
              Son kaynak kontrolü başarısız{status?.lastHttpStatusCode ? ` · HTTP ${status.lastHttpStatusCode}` : ''}
            </span>
          )}
        </div>
      </section>

      <section className="dashboard" aria-label="Tesla Supercharger haritası">
        <aside className="station-panel">
          <div className="panel-heading">
            <div>
              <h2>Şarj noktaları</h2>
              <p>{loading && !data ? 'Veriler yükleniyor…' : `${filteredStations.length} istasyon listeleniyor`}</p>
            </div>
            <span className="count-pill">{data?.actualStationCount ?? '—'}</span>
          </div>

          <label className="search-box">
            <span aria-hidden="true">⌕</span>
            <input
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Şehir veya istasyon ara"
              aria-label="Şehir veya istasyon ara"
            />
            {search && <button aria-label="Aramayı temizle" onClick={() => setSearch('')}>×</button>}
          </label>

          {data && (
            <div className={`expected-note ${data.matchesExpectedCount === false ? 'attention' : ''}`}>
              <span aria-hidden="true">{data.matchesExpectedCount === false ? '!' : '✓'}</span>
              {data.expectedStationCount
                ? `${data.expectedStationCount} beklenen istasyondan ${data.actualStationCount} kayıt`
                : `${data.actualStationCount} kayıt`}
            </div>
          )}

          {error && (
            <div className="error-card" role="alert">
              <strong>Veriler yüklenemedi</strong>
              <span>{error}</span>
              <button onClick={() => void refresh()}>Tekrar dene</button>
            </div>
          )}

          {!error && data && filteredStations.length === 0 && (
            <div className="empty-state">
              {stations.length === 0 ? 'Henüz istasyon kaydı yok.' : 'Aramana uygun istasyon bulunamadı.'}
            </div>
          )}

          <div className="station-list" aria-label="İstasyon listesi">
            {filteredStations.map((station) => (
              <button
                className={`station-row ${selectedId === station.externalId ? 'selected' : ''}`}
                key={`${station.sourceId}:${station.externalId}`}
                onClick={() => setSelectedId(station.externalId)}
              >
                <span className="station-icon" aria-hidden="true"><span /></span>
                <span className="station-row-text">
                  <strong>{station.displayName}</strong>
                  <span>{[station.district, station.city].filter(Boolean).join(', ') || station.operatorName}</span>
                </span>
                <span className="row-arrow" aria-hidden="true">↗</span>
              </button>
            ))}
          </div>
          <div className="panel-footer">
            <span className="data-source-mark">T</span>
            <span>Tesla kaynak verisi</span>
            <span className="footer-time">{formatDate(status?.lastSuccessUtc ?? data?.fetchedAtUtc ?? null)}</span>
          </div>
        </aside>

        <div className="map-frame">
          {error && !data ? (
            <div className="map-placeholder">
              <div className="placeholder-symbol">⌖</div>
              <strong>Harita verisi bekleniyor</strong>
              <span>API bağlantısı sağlandığında istasyonlar burada görünecek.</span>
            </div>
          ) : (
            <MapContainer center={turkeyCenter} zoom={5.5} scrollWheelZoom className="station-map">
              <TileLayer
                attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> katkıda bulunanlar'
                url="https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png"
              />
              <MapFocus stations={filteredStations} station={selectedStation} />
              {filteredStations.map((station) => (
                <CircleMarker
                  key={`${station.sourceId}:${station.externalId}`}
                  center={[station.latitude, station.longitude]}
                  radius={selectedId === station.externalId ? 10 : 7}
                  pathOptions={{
                    color: '#fff',
                    weight: 2,
                    fillColor: selectedId === station.externalId ? '#0d9488' : '#e9583e',
                    fillOpacity: 0.96,
                  }}
                  eventHandlers={{ click: () => setSelectedId(station.externalId) }}
                >
                  <Popup>
                    <div className="map-popup">
                      <strong>{station.displayName}</strong>
                      <span>{[station.district, station.city].filter(Boolean).join(', ') || station.operatorName}</span>
                      <small>{station.latitude.toFixed(5)}, {station.longitude.toFixed(5)}</small>
                    </div>
                  </Popup>
                </CircleMarker>
              ))}
            </MapContainer>
          )}
          <div className="map-badge"><span className="legend-dot" />{filteredStations.length} nokta</div>
          {loading && data && <div className="refreshing-indicator">Güncelleniyor…</div>}
        </div>
      </section>

      <footer className="page-footer">
        <span>Harita noktaları API’de saklanan son Tesla kaynak verisinden alınır.</span>
        <span>OpenStreetMap harita katmanı</span>
      </footer>
    </main>
  )
}

export default App
