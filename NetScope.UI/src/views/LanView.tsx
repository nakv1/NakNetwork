import React, { useMemo, useState } from 'react';
import { bridge } from '../bridge';
import { useI18n } from '../i18n';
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
  const { tr } = useI18n();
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
          <h1 className="page-title">{tr('Домашняя сеть', 'Home Network')}</h1>
          <div className="page-subtitle">
            {tr(
              'Устройства, подключённые к роутеру, и программы на этом ПК, использующие сеть прямо сейчас',
              'Devices connected to your router and local apps using the network right now',
            )}
          </div>
        </div>

        <div className="page-actions">
          {tab === 'devices' ? (
            <>
              {lan?.gatewayIp && (
                <button className="btn" onClick={() => onOpenRouter(lan.gatewayIp)}>
                  <IconExternal />
                  {tr(`Роутер (${lan.gatewayIp})`, `Router (${lan.gatewayIp})`)}
                </button>
              )}
              <button className="btn primary" disabled={lanLoading} onClick={onScanLan}>
                <IconRefresh className={lanLoading ? 'spin' : undefined} />
                {lanLoading ? tr('Сканирую сеть...', 'Scanning LAN...') : tr('Сканировать LAN', 'Scan LAN')}
              </button>
            </>
          ) : (
            <button
              className="btn primary"
              disabled={appsLoading}
              onClick={() => onRefreshApps(showAllApps)}
            >
              <IconRefresh className={appsLoading ? 'spin' : undefined} />
              {tr('Обновить список', 'Refresh List')}
            </button>
          )}
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'devices' ? 'active' : ''}`} onClick={() => setTab('devices')}>
          {tr(`Устройства LAN (${lan?.devices.length ?? 0})`, `LAN Devices (${lan?.devices.length ?? 0})`)}
        </button>
        <button className={`subtab ${tab === 'apps' ? 'active' : ''}`} onClick={() => setTab('apps')}>
          {tr(`Программы в сети (${apps?.apps.length ?? 0})`, `Network Apps (${apps?.apps.length ?? 0})`)}
        </button>
      </div>

      <div className="page-body">
        {tab === 'devices' && (
          <>
            {lan && !lan.errorMessage && (
              <div className="banner" style={{ marginBottom: 12 }}>
                <span>
                  {tr('Адаптер:', 'Adapter:')} <strong>{lan.adapterName}</strong> · {tr('Подсеть', 'Subnet')}{' '}
                  <span className="mono">{lan.subnetCidr}</span> · {tr('Шлюз', 'Gateway')}{' '}
                  <span className="mono">{lan.gatewayIp || '-'}</span>
                </span>
                <span className="mono" style={{ color: 'var(--muted)' }}>
                  {tr('Время скана:', 'Scan time:')} {(lan.durationMs / 1000).toFixed(1)} {tr('с', 's')}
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
                    <th>{tr('IP адрес', 'IP Address')}</th>
                    <th>{tr('MAC адрес', 'MAC Address')}</th>
                    <th>{tr('Роль', 'Role')}</th>
                    <th>{tr('Производитель (OUI)', 'Vendor (OUI)')}</th>
                    <th>{tr('Пинг', 'Ping')}</th>
                    <th>{tr('Имя хоста', 'Hostname')}</th>
                    <th>{tr('Проверка', 'Check')}</th>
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
                            <span style={{ color: 'var(--accent-text)', fontWeight: 600 }}>{tr('Роутер', 'Router')}</span>
                          ) : d.isLocalHost ? (
                            <span style={{ color: 'var(--ok)', fontWeight: 600 }}>{tr('Этот ПК', 'This PC')}</span>
                          ) : d.isIoT ? (
                            <span style={{ color: 'var(--info)' }}>IoT</span>
                          ) : (
                            <span style={{ color: 'var(--muted)' }}>{tr('Устройство', 'Device')}</span>
                          )}
                        </td>
                        <td>{d.vendor}</td>
                        <td className="mono">
                          {livePing
                            ? livePing.avgMs != null
                              ? `${livePing.avgMs.toFixed(1)} ${tr('мс', 'ms')}`
                              : `${tr('потери', 'loss')} ${livePing.lossPercent}%`
                            : d.pingMs != null
                              ? `${d.pingMs.toFixed(0)} ${tr('мс', 'ms')}`
                              : '-'}
                        </td>
                        <td>{d.hostname || '-'}</td>
                        <td>
                          {d.isLocalHost ? (
                            <span style={{ color: 'var(--muted)', fontSize: 12.5 }}>{tr('Локально', 'Local')}</span>
                          ) : (
                            <button
                              className="btn sm"
                              disabled={pingingIp === d.ipAddress}
                              onClick={() => void runDevicePing(d.ipAddress)}
                            >
                              {pingingIp === d.ipAddress
                                ? tr('Пинг...', 'Pinging...')
                                : livePing
                                  ? livePing.lossPercent > 0
                                    ? `${livePing.received}/${livePing.sent} · ${tr('Повторить', 'Retry')}`
                                    : `${livePing.minMs}-${livePing.maxMs} ${tr('мс', 'ms')}`
                                  : tr('Пинг', 'Ping')}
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
                            ? tr('Выполняется L2 ARP-сканирование домашней подсети...', 'Running L2 ARP scan across your local subnet...')
                            : tr('Нажми «Сканировать LAN», чтобы найти устройства на роутере.', 'Click "Scan LAN" to discover devices on your network.')}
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
                  {tr('Трафик', 'Traffic')} ({apps.activeInterfaceTraffic.adapterName}):{' '}
                  <strong className="mono">
                    ↓ {apps.activeInterfaceTraffic.downloadMbps.toFixed(2)} {tr('Мбит/с', 'Mbps')}
                  </strong>{' '}
                  ·{' '}
                  <strong className="mono">
                    ↑ {apps.activeInterfaceTraffic.uploadMbps.toFixed(2)} {tr('Мбит/с', 'Mbps')}
                  </strong>
                </span>
                <span className="mono" style={{ color: 'var(--muted)' }}>
                  TCP: {apps.totalTcpConnections} ({tr('акт.', 'est.')} {apps.totalEstablished}) · UDP: {apps.totalUdpEndpoints}
                </span>
              </div>
            )}

            <div className="table-toolbar">
              <div className="search-wrap">
                <span className="search-icon">
                  <IconSearch />
                </span>
                <input
                  className="search-input"
                  value={appSearch}
                  onChange={(e) => setAppSearch(e.target.value)}
                  placeholder={tr('Поиск программы, PID или IP...', 'Search app, PID, or remote IP...')}
                />
                {appSearch && (
                  <button className="search-clear" onClick={() => setAppSearch('')}>
                    <IconClose />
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
                {tr('Показать также слушающие порты', 'Include listening ports')}
              </label>
            </div>

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>{tr('Программа', 'Process')}</th>
                    <th>PID</th>
                    <th>{tr('Активных', 'Active')}</th>
                    <th>TCP / UDP</th>
                    <th>{tr('Хостов', 'Hosts')}</th>
                    <th>{tr('Удалённые адреса / порты', 'Remote Endpoints / Ports')}</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredApps.map((a) => (
                    <tr key={`${a.processName}-${a.processId}`}>
                      <td style={{ fontWeight: 600 }}>{a.processName}</td>
                      <td className="mono">{a.processId}</td>
                      <td className="mono" style={{ color: a.externalConnections > 0 ? 'var(--accent-text)' : 'var(--muted)' }}>
                        {a.establishedConnections}
                      </td>
                      <td className="mono">
                        {a.totalTcpConnections} / {a.udpEndpointsCount}
                      </td>
                      <td className="mono">{a.uniqueRemoteHostsCount}</td>
                      <td className="mono" style={{ color: 'var(--text-sub)', fontSize: 12 }}>
                        {a.sampleRemoteEndpoints.length > 0
                          ? a.sampleRemoteEndpoints.join(', ')
                          : a.listeningPorts.length > 0
                            ? `${tr('Слушает:', 'Listening:')} ${a.listeningPorts.slice(0, 6).join(', ')}`
                            : '-'}
                      </td>
                    </tr>
                  ))}
                  {filteredApps.length === 0 && (
                    <tr>
                      <td colSpan={6}>
                        <div className="empty-state">
                          {appsLoading
                            ? tr('Чтение активных соединений...', 'Reading active network connections...')
                            : tr('Подходящих программ не найдено.', 'No matching network processes found.')}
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
