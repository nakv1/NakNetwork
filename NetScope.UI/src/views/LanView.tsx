import React, { useMemo, useState } from 'react';
import { bridge } from '../bridge';
import { HostPingSummary, LanScanResult, NetworkAppsSnapshot } from '../types';
import { IconClose, IconExternal, IconRefresh, IconSearch } from '../components/Icons';

interface Props {
  lan: LanScanResult | null;
  apps: NetworkAppsSnapshot | null;
  lanLoading: boolean;
  appsLoading: boolean;
  onScanLan: () => void;
  onRefreshApps: (includeListening: boolean) => void;
  onOpenRouter: (ip: string) => void;
}

export const LanView: React.FC<Props> = ({
  lan,
  apps,
  lanLoading,
  appsLoading,
  onScanLan,
  onRefreshApps,
  onOpenRouter,
}) => {
  const [tab, setTab] = useState<'devices' | 'apps'>('devices');
  const [appSearch, setAppSearch] = useState('');
  const [showAllApps, setShowAllApps] = useState(false);
  const [pingingIp, setPingingIp] = useState<string | null>(null);
  const [pingResults, setPingResults] = useState<Record<string, HostPingSummary>>({});

  const runDevicePing = async (ip: string) => {
    setPingingIp(ip);
    try {
      const res = await bridge.invoke<HostPingSummary>('network.pingHost', { host: ip, count: 4 });
      setPingResults((prev) => ({ ...prev, [ip]: res }));
    } finally {
      setPingingIp((curr) => (curr === ip ? null : curr));
    }
  };

  const filteredApps = useMemo(() => {
    const q = appSearch.trim().toLowerCase();
    return (apps?.apps ?? []).filter((a) => {
      if (!q) return true;
      return (
        a.processName.toLowerCase().includes(q) ||
        String(a.processId).includes(q) ||
        a.sampleRemoteEndpoints.some((e) => e.toLowerCase().includes(q))
      );
    });
  }, [apps, appSearch]);

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">Домашняя сеть</h1>
          <div className="page-subtitle">
            Устройства, подключённые к роутеру, и программы на этом ПК, использующие сеть прямо сейчас
          </div>
        </div>

        <div className="page-actions">
          {tab === 'devices' ? (
            <>
              {lan?.gatewayIp && (
                <button className="btn" onClick={() => onOpenRouter(lan.gatewayIp)}>
                  <IconExternal />
                  Роутер ({lan.gatewayIp})
                </button>
              )}
              <button className="btn primary" disabled={lanLoading} onClick={onScanLan}>
                <IconRefresh className={lanLoading ? 'spin' : undefined} />
                {lanLoading ? 'Сканирую сеть...' : 'Сканировать LAN'}
              </button>
            </>
          ) : (
            <button
              className="btn primary"
              disabled={appsLoading}
              onClick={() => onRefreshApps(showAllApps)}
            >
              <IconRefresh className={appsLoading ? 'spin' : undefined} />
              Обновить список
            </button>
          )}
        </div>
      </div>

      <div className="subtabs-bar">
        <button
          className={`subtab ${tab === 'devices' ? 'active' : ''}`}
          onClick={() => setTab('devices')}
        >
          Устройства LAN ({lan?.devices.length ?? 0})
        </button>
        <button
          className={`subtab ${tab === 'apps' ? 'active' : ''}`}
          onClick={() => setTab('apps')}
        >
          Программы в сети ({apps?.apps.length ?? 0})
        </button>
      </div>

      <div className="page-body">
        {tab === 'devices' && (
          <>
            {lan && !lan.errorMessage && (
              <div className="banner" style={{ marginBottom: 12 }}>
                <span>
                  Адаптер: <strong>{lan.adapterName}</strong> · Подсеть <span className="mono">{lan.subnetCidr}</span> · Шлюз <span className="mono">{lan.gatewayIp || '-'}</span>
                </span>
                <span className="mono" style={{ color: 'var(--muted)' }}>
                  Время скана: {(lan.durationMs / 1000).toFixed(1)} с
                </span>
              </div>
            )}

            {lan?.errorMessage && (
              <div className="banner crit">
                <span>{lan.errorMessage}</span>
              </div>
            )}

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>IP адрес</th>
                    <th>MAC адрес</th>
                    <th>Роль</th>
                    <th>Производитель (OUI)</th>
                    <th>Пинг</th>
                    <th>Имя хоста</th>
                    <th>Проверка</th>
                  </tr>
                </thead>
                <tbody>
                  {(lan?.devices ?? []).map((d) => {
                    const livePing = pingResults[d.ipAddress];
                    return (
                      <tr key={d.ipAddress} className={d.isGateway || d.isLocalHost ? 'row-connected' : ''}>
                        <td className="mono" style={{ fontWeight: 600 }}>{d.ipAddress}</td>
                        <td className="mono">{d.macAddress || '-'}</td>
                        <td>
                          {d.isGateway ? (
                            <span style={{ color: 'var(--accent-text)', fontWeight: 600 }}>Роутер</span>
                          ) : d.isLocalHost ? (
                            <span style={{ color: 'var(--ok)', fontWeight: 600 }}>Этот ПК</span>
                          ) : d.isIoT ? (
                            <span style={{ color: 'var(--info)' }}>IoT</span>
                          ) : (
                            <span style={{ color: 'var(--muted)' }}>Устройство</span>
                          )}
                        </td>
                        <td>{d.vendor}</td>
                        <td className="mono">
                          {livePing
                            ? livePing.avgMs != null
                              ? `${livePing.avgMs.toFixed(1)} мс`
                              : `потери ${livePing.lossPercent}%`
                            : d.pingMs != null
                              ? `${d.pingMs.toFixed(0)} мс`
                              : '-'}
                        </td>
                        <td>{d.hostname || '-'}</td>
                        <td>
                          {d.isLocalHost ? (
                            <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>Локально</span>
                          ) : (
                            <button
                              className="btn sm"
                              disabled={pingingIp === d.ipAddress}
                              onClick={() => void runDevicePing(d.ipAddress)}
                            >
                              {pingingIp === d.ipAddress
                                ? 'Пинг...'
                                : livePing
                                  ? livePing.lossPercent > 0
                                    ? `${livePing.received}/${livePing.sent} · Повторить`
                                    : `${livePing.minMs}-${livePing.maxMs} мс`
                                  : 'Пинг'}
                            </button>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                  {(!lan || lan.devices.length === 0) && (
                    <tr>
                      <td colSpan={7}>
                        <div className="empty-state">
                          {lanLoading
                            ? 'Выполняется L2 ARP-сканирование домашней подсети...'
                            : 'Нажми «Сканировать LAN», чтобы найти устройства на роутере.'}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </>
        )}

        {tab === 'apps' && (
          <>
            {apps?.activeInterfaceTraffic && (
              <div className="banner" style={{ marginBottom: 12 }}>
                <span>
                  Текущий трафик ({apps.activeInterfaceTraffic.adapterName}):{' '}
                  <strong className="mono">↓ {apps.activeInterfaceTraffic.downloadMbps.toFixed(2)} Мбит/с</strong> ·{' '}
                  <strong className="mono">↑ {apps.activeInterfaceTraffic.uploadMbps.toFixed(2)} Мбит/с</strong>
                </span>
                <span className="mono" style={{ color: 'var(--muted)' }}>
                  TCP: {apps.totalTcpConnections} (активных {apps.totalEstablished}) · UDP: {apps.totalUdpEndpoints}
                </span>
              </div>
            )}

            <div className="table-toolbar">
              <div className="search-box" style={{ minWidth: 260 }}>
                <span className="search-box-icon">
                  <IconSearch />
                </span>
                <input
                  className="search-input"
                  value={appSearch}
                  onChange={(e) => setAppSearch(e.target.value)}
                  placeholder="Поиск: программа, PID, IP..."
                  onKeyDown={(e) => {
                    if (e.key === 'Escape') setAppSearch('');
                  }}
                />
                {appSearch && (
                  <button className="search-clear" onClick={() => setAppSearch('')}>
                    <IconClose size={13} />
                  </button>
                )}
              </div>

              <label className="switch">
                <input
                  type="checkbox"
                  checked={showAllApps}
                  onChange={(e) => {
                    const next = e.target.checked;
                    setShowAllApps(next);
                    onRefreshApps(next);
                  }}
                />
                Показать слушающие порты без активных соединений
              </label>
            </div>

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Программа</th>
                    <th>PID</th>
                    <th>Внешних TCP</th>
                    <th>Всего TCP</th>
                    <th>UDP</th>
                    <th>Хостов</th>
                    <th>Удалённые адреса / порты</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredApps.map((app) => (
                    <tr key={app.processId}>
                      <td>
                        <div style={{ fontWeight: 600 }}>{app.processName}</div>
                        {app.executablePath && (
                          <div style={{ fontSize: 11, color: 'var(--muted)', maxWidth: 260, overflow: 'hidden', textOverflow: 'ellipsis' }}>
                            {app.executablePath}
                          </div>
                        )}
                      </td>
                      <td className="mono" style={{ color: 'var(--muted)' }}>{app.processId}</td>
                      <td className="mono" style={{ fontWeight: 650, color: app.externalConnections > 0 ? 'var(--accent-text)' : 'var(--muted)' }}>
                        {app.externalConnections}
                      </td>
                      <td className="mono">{app.totalTcpConnections}</td>
                      <td className="mono">{app.udpEndpointsCount}</td>
                      <td className="mono">{app.uniqueRemoteHostsCount}</td>
                      <td className="mono" style={{ color: 'var(--text-sub)', fontSize: 12 }}>
                        {app.sampleRemoteEndpoints.length > 0
                          ? app.sampleRemoteEndpoints.slice(0, 3).join(', ')
                          : app.listeningPorts.length > 0
                            ? `Слушает порты: ${app.listeningPorts.slice(0, 6).join(', ')}`
                            : '-'}
                      </td>
                    </tr>
                  ))}
                  {filteredApps.length === 0 && (
                    <tr>
                      <td colSpan={7}>
                        <div className="empty-state">
                          {appsLoading ? 'Сбор активных соединений...' : 'Активных сетевых приложений не найдено.'}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </>
        )}
      </div>
    </>
  );
};
