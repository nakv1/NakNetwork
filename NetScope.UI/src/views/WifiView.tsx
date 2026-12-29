import React, { useEffect, useMemo, useState } from 'react';
import { useI18n } from '../i18n';
import { exportCsvFile } from '../utils/csv';
import {
  BandRecommendation,
  UiMode,
  WifiBand,
  WifiNetworkInfo,
  WifiScanPayload,
  WifiTab,
} from '../types';
import { IconClose, IconCopy, IconExport, IconRefresh, IconSearch } from '../components/Icons';
import { WifiSpectrumChart } from '../components/WifiSpectrumChart';

interface Props {
  data: WifiScanPayload | null;
  loading: boolean;
  uiMode: UiMode;
  smartHomeNoDfs: boolean;
  activeTab: WifiTab;
  autoRefreshSec: number;
  onAutoRefreshChange: (sec: number) => void;
  onTabChange: (tab: WifiTab) => void;
  onScan: (activeScan: boolean) => void;
  onToggleSmartHome: (val: boolean) => void;
  onOpenLocationSettings: () => void;
  onOpenRouterGuide: () => void;
  onCopyNotice: (msg: string) => void;
}

type SortKey =
  | 'ssid'
  | 'signalQuality'
  | 'rssiDbm'
  | 'band'
  | 'channel'
  | 'channelWidthMhz'
  | 'maxSpeedMbps'
  | 'vendor'
  | 'security';

function formatBand(band: WifiBand, isEn = false): string {
  if (band === 'Band24GHz') return isEn ? '2.4 GHz' : '2,4 ГГц';
  if (band === 'Band5GHz') return isEn ? '5 GHz' : '5 ГГц';
  if (band === 'Band6GHz') return isEn ? '6 GHz' : '6 ГГц';
  return '-';
}

function signalColor(rssi: number): string {
  if (rssi >= -62) return 'var(--ok)';
  if (rssi >= -76) return 'var(--warn)';
  return 'var(--crit)';
}

export const WifiView: React.FC<Props> = ({
  data,
  loading,
  uiMode,
  smartHomeNoDfs,
  activeTab,
  autoRefreshSec,
  onAutoRefreshChange,
  onTabChange,
  onScan,
  onToggleSmartHome,
  onOpenLocationSettings,
  onOpenRouterGuide,
  onCopyNotice,
}) => {
  const { lang, tr } = useI18n();
  const isEn = lang === 'en';
  const [search, setSearch] = useState('');
  const [bandFilter, setBandFilter] = useState<'all' | '24' | '5'>('all');
  const [spectrumBand, setSpectrumBand] = useState<WifiBand>('Band24GHz');
  const [showAllColumnsOverride, setShowAllColumnsOverride] = useState<boolean | null>(null);
  const [sortKey, setSortKey] = useState<SortKey>('signalQuality');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('desc');
  const [selectedBssid, setSelectedBssid] = useState<string | null>(null);
  const [rssiHistory, setRssiHistory] = useState<Record<string, number[]>>({});

  const showAllColumns = showAllColumnsOverride ?? uiMode === 'engineer';
  const scan = data?.scan ?? null;
  const advice = data?.advice ?? null;
  const networks = scan?.networks ?? [];
  const connectedIface = scan?.interfaces.find((i) => i.connectedBssid) ?? scan?.interfaces[0];

  // Копим компактную историю сигнала для каждой точки доступа при каждом скане
  useEffect(() => {
    if (!scan || scan.networks.length === 0) return;
    setRssiHistory((prev) => {
      const next = { ...prev };
      for (const n of scan.networks) {
        const arr = next[n.bssid] ? [...next[n.bssid], n.rssiDbm] : [n.rssiDbm];
        next[n.bssid] = arr.slice(-24);
      }
      return next;
    });
  }, [scan]);

  const filteredNetworks = useMemo(() => {
    const q = search.trim().toLowerCase();
    return networks
      .filter((n) => {
        if (bandFilter === '24' && n.band !== 'Band24GHz') return false;
        if (bandFilter === '5' && n.band !== 'Band5GHz') return false;
        if (!q) return true;
        return (
          n.ssid.toLowerCase().includes(q) ||
          n.bssid.toLowerCase().includes(q) ||
          n.vendor.toLowerCase().includes(q) ||
          n.routerModel.toLowerCase().includes(q) ||
          n.security.toLowerCase().includes(q) ||
          String(n.channel).includes(q)
        );
      })
      .sort((a, b) => {
        if (
          a.isConnected !== b.isConnected &&
          (sortKey === 'signalQuality' || sortKey === 'rssiDbm') &&
          sortDir === 'desc'
        ) {
          return a.isConnected ? -1 : 1;
        }
        const mul = sortDir === 'asc' ? 1 : -1;
        switch (sortKey) {
          case 'ssid':
            return a.ssid.localeCompare(b.ssid) * mul;
          case 'signalQuality':
            return (a.signalQuality - b.signalQuality || a.rssiDbm - b.rssiDbm) * mul;
          case 'rssiDbm':
            return (a.rssiDbm - b.rssiDbm) * mul;
          case 'band':
            return a.band.localeCompare(b.band) * mul;
          case 'channel':
            return (a.channel - b.channel) * mul;
          case 'channelWidthMhz':
            return (a.channelWidthMhz - b.channelWidthMhz) * mul;
          case 'maxSpeedMbps':
            return (a.maxSpeedMbps - b.maxSpeedMbps) * mul;
          case 'vendor':
            return a.vendor.localeCompare(b.vendor) * mul;
          case 'security':
            return a.security.localeCompare(b.security) * mul;
        }
      });
  }, [networks, search, bandFilter, sortKey, sortDir]);

  const selectedNetwork = useMemo(
    () => networks.find((n) => n.bssid === selectedBssid) ?? null,
    [networks, selectedBssid],
  );

  const toggleSort = (key: SortKey) => {
    if (sortKey === key) {
      setSortDir((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortKey(key);
      setSortDir(key === 'ssid' || key === 'vendor' || key === 'security' ? 'asc' : 'desc');
    }
  };

  const sortArrow = (key: SortKey) =>
    sortKey === key ? (sortDir === 'asc' ? ' ▲' : ' ▼') : '';

  const copyText = async (text: string, label: string) => {
    try {
      await navigator.clipboard.writeText(text);
      onCopyNotice(tr(`Скопировано: ${label}`, `Copied: ${label}`));
    } catch {
      onCopyNotice(tr('Не удалось скопировать в буфер обмена.', 'Failed to copy to clipboard.'));
    }
  };

  const renderSecurityText = (net: WifiNetworkInfo) => {
    if (net.security === 'Open' || net.security === 'WEP') {
      return <span className="sec-danger">{net.security} ({tr('открытая', 'open')})</span>;
    }
    return (
      <span className="sec-normal">
        {net.security}
        {net.wpsConfigured && <span className="sec-wps">· WPS</span>}
      </span>
    );
  };

  const renderSparkline = (bssid: string) => {
    const pts = rssiHistory[bssid] ?? [];
    if (pts.length < 2) {
      return (
        <span style={{ fontSize: 11.5, color: 'var(--muted)' }}>
          Включи автообновление (3/5 с) для живого графика сигнала
        </span>
      );
    }
    const w = 180;
    const h = 34;
    const poly = pts
      .map((v, i) => {
        const x = (i / (pts.length - 1)) * (w - 8) + 4;
        const clamped = Math.max(-95, Math.min(-35, v));
        const y = ((clamped - -35) / (-95 - -35)) * (h - 8) + 4;
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(' ');

    return (
      <svg width={w} height={h} style={{ display: 'block' }}>
        <polyline
          fill="none"
          stroke="var(--accent)"
          strokeWidth="1.8"
          strokeLinejoin="round"
          strokeLinecap="round"
          points={poly}
        />
      </svg>
    );
  };

  const renderBandAdviceCard = (title: string, rec?: BandRecommendation | null) => {
    if (!rec) {
      return (
        <div className="card">
          <h3 className="card-title">{title}</h3>
          <div className="empty-state" style={{ padding: '16px 0' }}>
            Сетей в этом диапазоне не обнаружено.
          </div>
        </div>
      );
    }

    return (
      <div className="card">
        <div className="card-header">
          <div>
            <h3 className="card-title">
              {title} {rec.ownSsid ? `- ${rec.ownSsid}` : ''}
            </h3>
            <div className="card-sub">
              {rec.currentChannel
                ? `Сейчас: канал ${rec.currentChannel} (${rec.currentWidthMhz ?? '-'} МГц, оценка ${rec.currentChannelScore ?? '-'}/100)`
                : 'Ваша сеть в этом диапазоне не определена'}
            </div>
          </div>
          <span className={`pill ${rec.shouldChange ? 'warn' : 'ok'}`}>
            {rec.shouldChange ? 'Есть канал чище' : 'Оптимально'}
          </span>
        </div>

        <div
          style={{
            padding: '9px 12px',
            borderRadius: 7,
            background: 'var(--surface-2)',
            border: '1px solid var(--border)',
            marginBottom: 10,
            fontSize: 13,
            fontWeight: 500,
          }}
        >
          {rec.summary}
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 5 }}>
          {rec.reasons.map((r, i) => (
            <div key={i} style={{ fontSize: 12.5, color: 'var(--text-sub)' }}>
              • {r}
            </div>
          ))}
          {rec.warnings.map((w, i) => (
            <div key={`w-${i}`} style={{ fontSize: 12.5, color: 'var(--warn)' }}>
              ! {w}
            </div>
          ))}
        </div>
      </div>
    );
  };

  const exportWifiCsv = async () => {
    if (filteredNetworks.length === 0) return;
    try {
      const res = await exportCsvFile(
        `naknetwork-wifi-${new Date().toISOString().slice(0, 10)}.csv`,
        ['SSID', 'BSSID', 'Signal Quality %', 'RSSI dBm', 'Band', 'Channel', 'Width MHz', 'Security', 'WPS', 'Vendor', 'Model', 'Standard', 'Max Mbps', 'Country'],
        filteredNetworks.map((n) => [
          n.isHidden ? '<Hidden>' : n.ssid,
          n.bssid,
          n.signalQuality,
          n.rssiDbm,
          formatBand(n.band),
          n.channel,
          n.channelWidthMhz,
          n.security,
          n.wpsConfigured ? 'Yes' : 'No',
          n.vendor,
          n.routerModel,
          `${n.wifiGeneration} ${n.phyType}`.trim(),
          n.maxSpeedMbps,
          n.countryCode,
        ]),
      );
      if (res.saved && res.path) {
        onCopyNotice(tr(`Таблица Wi-Fi сохранена в CSV: ${res.path}`, `Wi-Fi table exported to CSV: ${res.path}`));
      }
    } catch (err) {
      onCopyNotice(err instanceof Error ? err.message : tr('Ошибка экспорта CSV', 'CSV export failed'));
    }
  };

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">{tr('Wi-Fi эфир', 'Wi-Fi Analyzer')}</h1>
          <div className="page-subtitle">
            {connectedIface
              ? `${connectedIface.connectedSsid || tr('Не подключено', 'Disconnected')} · ${formatBand(connectedIface.band, isEn)} · ${tr('Кан.', 'Ch')} ${connectedIface.channel} · ${tr('Качество', 'Quality')} ${connectedIface.signalQuality}% · ${tr('Линк', 'Link')} ${Math.round(connectedIface.rxRateMbps)}/${Math.round(connectedIface.txRateMbps)} ${tr('Мбит/с', 'Mbps')}`
              : tr('Сканирование соседних сетей, спектр каналов и умный советник', 'Neighbor Wi-Fi scanner, channel spectrum, and smart channel advisor')}
          </div>
        </div>

        <div className="page-actions">
          {uiMode === 'engineer' && activeTab === 'table' && filteredNetworks.length > 0 && (
            <button className="btn" onClick={() => void exportWifiCsv()} title={tr('Экспорт таблицы Wi-Fi в CSV (Excel)', 'Export Wi-Fi table to CSV (Excel)')}>
              <IconExport />
              CSV
            </button>
          )}
          <select
            className="text-input"
            style={{ height: 36, fontSize: 13 }}
            value={autoRefreshSec}
            onChange={(e) => onAutoRefreshChange(Number(e.target.value))}
            title={tr('Интервал автоматического обновления списка Wi-Fi', 'Auto-refresh interval')}
          >
            <option value={0}>{tr('Авто: Выкл', 'Auto: Off')}</option>
            <option value={3}>{tr('Авто: 3 сек', 'Auto: 3s')}</option>
            <option value={5}>{tr('Авто: 5 сек', 'Auto: 5s')}</option>
            <option value={10}>{tr('Авто: 10 сек', 'Auto: 10s')}</option>
          </select>
          <button className="btn" disabled={loading} onClick={() => onScan(false)}>
            <IconRefresh className={loading ? 'spin' : undefined} />
            {tr('Обновить', 'Refresh')}
          </button>
          <button className="btn primary" disabled={loading} onClick={() => onScan(true)}>
            {tr('Активный скан', 'Active Scan')}
          </button>
        </div>
      </div>

      <div className="subtabs-bar" role="tablist">
        <button
          className={`subtab ${activeTab === 'table' ? 'active' : ''}`}
          onClick={() => onTabChange('table')}
        >
          {tr(`Таблица Wi-Fi (${networks.length})`, `Wi-Fi Table (${networks.length})`)}
        </button>
        <button
          className={`subtab ${activeTab === 'spectrum' ? 'active' : ''}`}
          onClick={() => onTabChange('spectrum')}
        >
          {tr('Спектр каналов', 'Channel Spectrum')}
        </button>
        <button
          className={`subtab ${activeTab === 'advisor' ? 'active' : ''}`}
          onClick={() => onTabChange('advisor')}
        >
          {tr('Советник', 'Advisor')}
        </button>
      </div>

      <div className="page-body">
        {scan?.locationPermissionDenied && (
          <div className="banner warn">
            <span>
              Windows 11 заблокировала список соседних Wi-Fi сетей - включи доступ к местоположению для классических приложений.
            </span>
            <button className="btn sm" onClick={onOpenLocationSettings}>
              Открыть настройки
            </button>
          </div>
        )}

        {scan?.errorMessage && !scan.locationPermissionDenied && (
          <div className="banner crit">
            <span>{scan.errorMessage}</span>
          </div>
        )}

        {/* ===== ВКЛАДКА 1: СТРОГАЯ ТАБЛИЦА WI-FI (как WifiInfoView) ===== */}
        {activeTab === 'table' && (
          <>
            <div className="table-toolbar">
              <div className="toolbar-group">
                <div className="search-box">
                  <span className="search-box-icon">
                    <IconSearch />
                  </span>
                  <input
                    className="search-input"
                    value={search}
                    onChange={(e) => setSearch(e.target.value)}
                    placeholder={tr('Поиск: сеть, MAC, роутер...', 'Search SSID, MAC, router...')}
                    onKeyDown={(e) => {
                      if (e.key === 'Escape') setSearch('');
                    }}
                  />
                  {search && (
                    <button className="search-clear" onClick={() => setSearch('')} title={tr('Очистить', 'Clear')}>
                      <IconClose size={13} />
                    </button>
                  )}
                </div>

                <div className="seg-tabs">
                  <button
                    className={`seg-tab ${bandFilter === 'all' ? 'active' : ''}`}
                    onClick={() => setBandFilter('all')}
                  >
                    {tr('Все', 'All')} ({networks.length})
                  </button>
                  <button
                    className={`seg-tab ${bandFilter === '24' ? 'active' : ''}`}
                    onClick={() => setBandFilter('24')}
                  >
                    {tr('2,4 ГГц', '2.4 GHz')} ({networks.filter((n) => n.band === 'Band24GHz').length})
                  </button>
                  <button
                    className={`seg-tab ${bandFilter === '5' ? 'active' : ''}`}
                    onClick={() => setBandFilter('5')}
                  >
                    {tr('5 ГГц', '5 GHz')} ({networks.filter((n) => n.band === 'Band5GHz').length})
                  </button>
                </div>
              </div>

              <label className="switch">
                <input
                  type="checkbox"
                  checked={showAllColumns}
                  onChange={(e) => setShowAllColumnsOverride(e.target.checked)}
                />
                {tr('Все колонки (BSSID, PHY, страна, эфир)', 'All columns (BSSID, PHY, country, load)')}
              </label>
            </div>

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th className={sortKey === 'ssid' ? 'sorted' : ''} onClick={() => toggleSort('ssid')}>
                      {tr('Имя сети (SSID)', 'Network Name (SSID)')}{sortArrow('ssid')}
                    </th>
                    <th
                      className={sortKey === 'signalQuality' ? 'sorted' : ''}
                      onClick={() => toggleSort('signalQuality')}
                    >
                      {tr('Качество', 'Quality')}{sortArrow('signalQuality')}
                    </th>
                    <th className={sortKey === 'rssiDbm' ? 'sorted' : ''} onClick={() => toggleSort('rssiDbm')}>
                      {tr('Сигнал', 'Signal')}{sortArrow('rssiDbm')}
                    </th>
                    <th className={sortKey === 'band' ? 'sorted' : ''} onClick={() => toggleSort('band')}>
                      {tr('Диап.', 'Band')}{sortArrow('band')}
                    </th>
                    <th className={sortKey === 'channel' ? 'sorted' : ''} onClick={() => toggleSort('channel')}>
                      {tr('Кан.', 'Ch')}{sortArrow('channel')}
                    </th>
                    <th
                      className={sortKey === 'channelWidthMhz' ? 'sorted' : ''}
                      onClick={() => toggleSort('channelWidthMhz')}
                    >
                      {tr('Ширина', 'Width')}{sortArrow('channelWidthMhz')}
                    </th>
                    <th className={sortKey === 'security' ? 'sorted' : ''} onClick={() => toggleSort('security')}>
                      {tr('Защита', 'Security')}{sortArrow('security')}
                    </th>
                    <th className={sortKey === 'vendor' ? 'sorted' : ''} onClick={() => toggleSort('vendor')}>
                      {tr('Роутер / Производитель', 'Router / Vendor')}{sortArrow('vendor')}
                    </th>
                    {showAllColumns && <th>{tr('Стандарт', 'Standard')}</th>}
                    {showAllColumns && (
                      <th
                        className={sortKey === 'maxSpeedMbps' ? 'sorted' : ''}
                        onClick={() => toggleSort('maxSpeedMbps')}
                      >
                        {tr('Макс.', 'Max')}{sortArrow('maxSpeedMbps')}
                      </th>
                    )}
                    {showAllColumns && <th>{tr('Диапазон', 'Range')}</th>}
                    {showAllColumns && <th>BSSID (MAC)</th>}
                    {showAllColumns && <th>{tr('Стр.', 'Ctry')}</th>}
                    {showAllColumns && <th>{tr('Эфир / Кл.', 'Load / St.')}</th>}
                  </tr>
                </thead>
                <tbody>
                  {filteredNetworks.map((net) => {
                    const isSelected = net.bssid === selectedBssid;
                    return (
                      <tr
                        key={net.bssid}
                        className={`${net.isConnected ? 'row-connected' : ''} ${isSelected ? 'row-selected' : ''}`}
                        style={{ cursor: 'pointer' }}
                        onClick={() => setSelectedBssid(isSelected ? null : net.bssid)}
                      >
                        <td>
                          <span style={{ fontWeight: net.isConnected ? 650 : 500 }}>
                            {net.isHidden ? tr('<Скрытая>', '<Hidden>') : net.ssid}
                          </span>
                          {net.isConnected && <span className="tag-inline">· {tr('Ваша', 'Yours')}</span>}
                          {net.isOwnCompanionDevice && <span className="tag-inline iot">· {tr('Свой IoT', 'Own IoT')}</span>}
                          {net.isDfs && <span className="tag-inline dfs">· DFS</span>}
                        </td>
                        <td>
                          <div className="sig-cell">
                            <div className="sig-bar" style={{ width: 38 }}>
                              <div
                                className="sig-bar-fill"
                                style={{
                                  width: `${Math.max(6, Math.min(100, net.signalQuality))}%`,
                                  background: signalColor(net.rssiDbm),
                                }}
                              />
                            </div>
                            <span className="mono" style={{ fontWeight: 600 }}>
                              {net.signalQuality}%
                            </span>
                          </div>
                        </td>
                        <td className="mono" style={{ color: signalColor(net.rssiDbm) }}>
                          {net.rssiDbm} dBm
                        </td>
                        <td className="mono">{formatBand(net.band, isEn)}</td>
                        <td className="mono" style={{ fontWeight: 600 }}>{net.channel}</td>
                        <td className="mono">{net.channelWidthMhz} {tr('МГц', 'MHz')}</td>
                        <td>{renderSecurityText(net)}</td>
                        <td>
                          <span>{net.vendor}</span>
                          {net.routerModel && (
                            <span style={{ color: 'var(--muted)', marginLeft: 6, fontSize: 11.5 }}>
                              {net.routerModel}
                            </span>
                          )}
                        </td>
                        {showAllColumns && (
                          <td>
                            <span>{net.wifiGeneration || net.phyType}</span>
                            {net.wifiGeneration && (
                              <span style={{ color: 'var(--muted)', marginLeft: 5, fontSize: 11 }}>
                                {net.phyType}
                              </span>
                            )}
                          </td>
                        )}
                        {showAllColumns && (
                          <td className="mono">
                            {net.maxSpeedMbps > 0 ? `${Math.round(net.maxSpeedMbps)} Мбит/с` : '-'}
                          </td>
                        )}
                        {showAllColumns && <td className="mono">{net.channelRangeLabel}</td>}
                        {showAllColumns && <td className="mono">{net.bssid}</td>}
                        {showAllColumns && <td className="mono">{net.countryCode || '-'}</td>}
                        {showAllColumns && (
                          <td className="mono" style={{ color: 'var(--text-sub)' }}>
                            {net.channelUtilizationPercent != null ? `${net.channelUtilizationPercent}%` : '-'}
                            {net.stationsCount != null ? ` / ${net.stationsCount}` : ''}
                          </td>
                        )}
                      </tr>
                    );
                  })}
                  {filteredNetworks.length === 0 && (
                    <tr>
                      <td colSpan={showAllColumns ? 14 : 8}>
                        <div className="empty-state">
                          {loading ? 'Сканирование Wi-Fi эфира...' : 'Подходящих сетей не найдено.'}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>

            {/* Паспорт выбранной точки + живой спарклайн сигнала */}
            {selectedNetwork && (
              <div className="detail-strip">
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
                    <strong>
                      {selectedNetwork.isHidden ? '<Скрытая сеть>' : selectedNetwork.ssid}
                    </strong>
                    <span className="mono" style={{ color: 'var(--muted)', fontSize: 12 }}>
                      {selectedNetwork.bssid}
                    </span>
                    {selectedNetwork.routerModel && (
                      <span className="pill">{selectedNetwork.routerModel}</span>
                    )}
                    {renderSparkline(selectedNetwork.bssid)}
                  </div>
                  <div style={{ display: 'flex', gap: 6 }}>
                    <button
                      className="btn sm"
                      onClick={() => void copyText(selectedNetwork.bssid, selectedNetwork.bssid)}
                    >
                      <IconCopy size={13} />
                      Копировать MAC
                    </button>
                    <button className="btn sm" onClick={() => setSelectedBssid(null)}>
                      Закрыть
                    </button>
                  </div>
                </div>

                <div className="detail-grid">
                  <div>
                    <div className="kv-label">Качество и сигнал</div>
                    <div className="kv-val mono">
                      {selectedNetwork.signalQuality}% · {selectedNetwork.rssiDbm} dBm
                    </div>
                  </div>
                  <div>
                    <div className="kv-label">Частота и канал</div>
                    <div className="kv-val mono">
                      {selectedNetwork.frequencyMhz} МГц · кан. {selectedNetwork.channel} ({selectedNetwork.channelWidthMhz} МГц, {selectedNetwork.channelRangeLabel})
                    </div>
                  </div>
                  <div>
                    <div className="kv-label">Стандарт и макс. скорость</div>
                    <div className="kv-val">
                      {selectedNetwork.wifiGeneration || '-'} ({selectedNetwork.phyType}) · {selectedNetwork.maxSpeedMbps > 0 ? `${Math.round(selectedNetwork.maxSpeedMbps)} Мбит/с` : '-'}
                    </div>
                  </div>
                  <div>
                    <div className="kv-label">Защита и шифр</div>
                    <div className="kv-val">
                      {selectedNetwork.security} / {selectedNetwork.cipher} · WPS: {selectedNetwork.wpsConfigured ? 'Включён' : selectedNetwork.wpsConfigured === false ? 'Выкл' : 'Нет данных'}
                    </div>
                  </div>
                  <div>
                    <div className="kv-label">Производитель (OUI)</div>
                    <div className="kv-val">
                      {selectedNetwork.vendor} {selectedNetwork.wpsManufacturer ? `(${selectedNetwork.wpsManufacturer})` : ''}
                    </div>
                  </div>
                  <div>
                    <div className="kv-label">Страна / Загрузка / IE</div>
                    <div className="kv-val mono">
                      {selectedNetwork.countryCode || '-'} · Эфир: {selectedNetwork.channelUtilizationPercent != null ? `${selectedNetwork.channelUtilizationPercent}%` : '-'} · Клиентов: {selectedNetwork.stationsCount ?? '-'} · IE: {selectedNetwork.informationElementsCount}
                    </div>
                  </div>
                </div>
              </div>
            )}
          </>
        )}

        {/* ===== ВКЛАДКА 2: СПЕКТР КАНАЛОВ ===== */}
        {activeTab === 'spectrum' && (
          <>
            <div className="table-toolbar">
              <div className="seg-tabs">
                <button
                  className={`seg-tab ${spectrumBand === 'Band24GHz' ? 'active' : ''}`}
                  onClick={() => setSpectrumBand('Band24GHz')}
                >
                  2,4 ГГц ({networks.filter((n) => n.band === 'Band24GHz').length})
                </button>
                <button
                  className={`seg-tab ${spectrumBand === 'Band5GHz' ? 'active' : ''}`}
                  onClick={() => setSpectrumBand('Band5GHz')}
                >
                  5 ГГц ({networks.filter((n) => n.band === 'Band5GHz').length})
                </button>
              </div>

              <label className="switch">
                <input
                  type="checkbox"
                  checked={smartHomeNoDfs}
                  onChange={(e) => onToggleSmartHome(e.target.checked)}
                />
                Режим «Умный дом / ТВ (без DFS)»
              </label>
            </div>

            <WifiSpectrumChart
              band={spectrumBand}
              networks={networks}
              channelScores={
                spectrumBand === 'Band24GHz'
                  ? advice?.band24?.channelScores ?? []
                  : advice?.band5?.channelScores ?? []
              }
              selectedBssid={selectedBssid}
              onSelectNetwork={(net) => setSelectedBssid(net.bssid)}
              smartHomeNoDfs={smartHomeNoDfs}
            />
          </>
        )}

        {/* ===== ВКЛАДКА 3: СОВЕТНИК КАНАЛОВ ===== */}
        {activeTab === 'advisor' && (
          <>
            <div className="banner" style={{ marginBottom: 12 }}>
              <div>
                <strong>Режим совместимости «Умный дом / ТВ»</strong>
                <div className="card-sub">
                  Исключает DFS-каналы (52 - 144) на 5 ГГц, чтобы телевизоры, колонки и репитеры не отваливались.
                </div>
              </div>
              <div className="toolbar-group">
                <label className="switch">
                  <input
                    type="checkbox"
                    checked={smartHomeNoDfs}
                    onChange={(e) => onToggleSmartHome(e.target.checked)}
                  />
                  {smartHomeNoDfs ? 'Включён' : 'Выключен'}
                </label>
                <button className="btn sm primary" onClick={onOpenRouterGuide}>
                  Инструкция для роутера
                </button>
              </div>
            </div>

            {advice?.routerHints && advice.routerHints.length > 0 && (
              <div className="banner warn" style={{ flexDirection: 'column', alignItems: 'flex-start', gap: 6 }}>
                <strong>Замечены особенности настройки роутера / репитеров:</strong>
                {advice.routerHints.map((hint, i) => (
                  <div key={i}>• {hint}</div>
                ))}
              </div>
            )}

            <div className="two-col">
              {renderBandAdviceCard('Диапазон 2,4 ГГц', advice?.band24)}
              {renderBandAdviceCard('Диапазон 5 ГГц', advice?.band5)}
            </div>

            {advice && advice.detectedCompanionDevices.length > 0 && (
              <div className="card" style={{ marginTop: 12 }}>
                <h3 className="card-title" style={{ marginBottom: 6 }}>
                  Свои IoT-спутники ({advice.detectedCompanionDevices.length})
                </h3>
                <div className="card-sub" style={{ marginBottom: 6 }}>
                  Повторяют канал твоего роутера и исключены из расчёта помех.
                </div>
                {advice.detectedCompanionDevices.map((d) => (
                  <div key={d.bssid} className="mono" style={{ fontSize: 12.5, color: 'var(--text-sub)' }}>
                    • {d.vendor} - {d.bssid} (канал {d.channel}, {d.rssiDbm} dBm)
                  </div>
                ))}
              </div>
            )}
          </>
        )}
      </div>
    </>
  );
};
