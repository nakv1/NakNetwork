import React from 'react';
import { useI18n } from '../i18n';
import {
  NavSection,
  NetworkAppsSnapshot,
  SystemDiagnosticsReport,
  WifiScanPayload,
} from '../types';
import { IconExport, IconRefresh } from '../components/Icons';

interface Props {
  wifi: WifiScanPayload | null;
  diagnostics: SystemDiagnosticsReport | null;
  apps: NetworkAppsSnapshot | null;
  loading: boolean;
  fixingId: string | null;
  onRefreshAll: () => void;
  onNavigate: (section: NavSection) => void;
  onApplyFix: (fixId: string) => void;
  onExportReport: () => void;
  onQuickSaveHistory: (tag: 'before' | 'after') => void;
  onCopySummary: (text: string) => void;
}

export const OverviewView: React.FC<Props> = ({
  wifi,
  diagnostics,
  apps,
  loading,
  fixingId,
  onRefreshAll,
  onNavigate,
  onApplyFix,
  onExportReport,
  onQuickSaveHistory,
  onCopySummary,
}) => {
  const { lang, tr } = useI18n();
  const iface = wifi?.scan.interfaces.find((i) => i.connectedBssid) ?? wifi?.scan.interfaces[0];
  const connectedNet = wifi?.scan.networks.find((n) => n.isConnected);
  const issues = diagnostics?.checks.filter((c) => c.severity === 'Critical' || c.severity === 'Warning') ?? [];
  const primaryRoute = diagnostics?.defaultRoutes[0];
  const traffic = apps?.activeInterfaceTraffic;

  const healthScore = diagnostics?.healthScore ?? null;
  const healthColor =
    healthScore == null
      ? 'var(--muted)'
      : healthScore >= 85
        ? 'var(--ok)'
        : healthScore >= 60
          ? 'var(--warn)'
          : 'var(--crit)';

  const buildTextSummary = () => {
    const lines: string[] = [
      `NakNetwork - ${tr('краткий отчёт по сети', 'network summary')} (${new Date().toLocaleString(lang === 'en' ? 'en-US' : 'ru-RU')})`,
      `${tr('ПК', 'PC')}: ${diagnostics?.machineName ?? '-'} | ${tr('Адаптер', 'Adapter')}: ${diagnostics?.primaryWifiAdapterDescription || iface?.description || '-'}`,
    ];
    if (connectedNet) {
      lines.push(
        `Wi-Fi: ${connectedNet.ssid || tr('<Скрытая>', '<Hidden>')} | ${connectedNet.band === 'Band5GHz' ? '5 GHz' : '2.4 GHz'} | Ch ${connectedNet.channel} (${connectedNet.channelWidthMhz} MHz) | ${connectedNet.rssiDbm} dBm (${connectedNet.signalQuality}%) | Link ${iface ? `${Math.round(iface.rxRateMbps)}/${Math.round(iface.txRateMbps)}` : '-'} Mbps`,
      );
    }
    if (diagnostics) {
      lines.push(`${tr('Состояние ПК', 'PC Health')}: ${diagnostics.healthScore}/100 - ${diagnostics.overallSummary}`);
      if (primaryRoute) {
        lines.push(`${tr('Маршрут', 'Route')}: ${primaryRoute.interfaceAlias} (gw ${primaryRoute.nextHop}, metric ${primaryRoute.totalMetric}${primaryRoute.isVpnOrTunnel ? ', VPN' : ''})`);
      }
      if (issues.length > 0) {
        lines.push(tr('Найденные проблемы:', 'Detected issues:'));
        for (const item of issues) {
          lines.push(`- ${item.title}: ${item.summary}`);
        }
      }
    }
    if (wifi?.advice?.band24) lines.push(`2.4 GHz: ${wifi.advice.band24.summary}`);
    if (wifi?.advice?.band5) lines.push(`5 GHz: ${wifi.advice.band5.summary}`);
    return lines.join('\n');
  };

  return (
    <>
      <div className="page-header" style={{ paddingBottom: 16 }}>
        <div className="page-title-block">
          <h1 className="page-title">{tr('Обзор сети', 'Network Overview')}</h1>
          <div className="page-subtitle">
            {diagnostics
              ? `${diagnostics.machineName} · ${diagnostics.primaryWifiAdapterDescription || tr('Сетевой адаптер', 'Network adapter')}`
              : tr('Проверка состояния Wi-Fi, адаптера Windows и маршрутов', 'Checking Wi-Fi, Windows adapter settings, and routes')}
          </div>
        </div>
        <div className="page-actions">
          <button
            className="btn"
            title={tr('Скопировать понятный текстовый отчёт для техподдержки или друга', 'Copy plain-text summary for support or a friend')}
            onClick={() => onCopySummary(buildTextSummary())}
          >
            {tr('Скопировать текст', 'Copy Summary')}
          </button>
          <button className="btn" onClick={onExportReport}>
            <IconExport />
            JSON
          </button>
          <button className="btn primary" disabled={loading} onClick={onRefreshAll}>
            <IconRefresh className={loading ? 'spin' : undefined} />
            {tr('Обновить всё', 'Refresh All')}
          </button>
        </div>
      </div>

      <div className="page-body">
        <div className="tiles-grid">
          <button className="tile" onClick={() => onNavigate('wifi')}>
            <div className="tile-label">
              <span>{tr('Wi-Fi подключение', 'Wi-Fi Connection')}</span>
              <span className="mono">{connectedNet ? `${connectedNet.rssiDbm} dBm` : '-'}</span>
            </div>
            <div className="tile-value">
              {iface?.connectedSsid || (loading ? tr('Проверка...', 'Checking...') : tr('Не подключено', 'Disconnected'))}
            </div>
            <div
              className="tile-meta mono"
              title={
                connectedNet
                  ? `${connectedNet.band === 'Band5GHz' ? '5 GHz' : '2.4 GHz'} · Ch ${connectedNet.channel} (${connectedNet.channelWidthMhz} MHz) · ${iface?.rxRateMbps ?? '-'} Mbps`
                  : ''
              }
            >
              {connectedNet
                ? `${connectedNet.band === 'Band5GHz' ? tr('5 ГГц', '5 GHz') : tr('2,4 ГГц', '2.4 GHz')} · ${tr('К', 'Ch ')}${connectedNet.channel} · ${iface ? Math.round(iface.rxRateMbps) : '-'} ${tr('Мбит/с', 'Mbps')}`
                : `${tr('Сетей в эфире', 'Networks seen')}: ${wifi?.scan.networks.length ?? 0}`}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('adapter')}>
            <div className="tile-label">
              <span>{tr('Состояние ПК и адаптера', 'PC & Adapter Health')}</span>
              {!diagnostics ? (
                <span className="pill">{tr('Проверка...', 'Checking...')}</span>
              ) : (
                <span className={`pill ${issues.length === 0 ? 'ok' : issues.some((i) => i.severity === 'Critical') ? 'crit' : 'warn'}`}>
                  {issues.length === 0 ? tr('Чисто', 'Clean') : tr(`Найдено: ${issues.length}`, `Issues: ${issues.length}`)}
                </span>
              )}
            </div>
            <div className="tile-value mono" style={{ color: healthColor }}>
              {healthScore != null ? `${healthScore} / 100` : <span className="skeleton-line" />}
            </div>
            <div className="tile-meta" title={diagnostics?.overallSummary || ''}>
              {diagnostics?.overallSummary || tr('Идёт проверка сетевого стека...', 'Inspecting network stack...')}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('adapter')}>
            <div className="tile-label">
              <span>{tr('Маршрут в интернет', 'Internet Route')}</span>
              {!diagnostics ? (
                <span className="pill">{tr('Проверка...', 'Checking...')}</span>
              ) : primaryRoute?.isVpnOrTunnel ? (
                <span className="pill warn">{tr('Через VPN', 'Via VPN')}</span>
              ) : (
                <span className="pill ok">{tr('Напрямую', 'Direct')}</span>
              )}
            </div>
            <div className="tile-value">
              {!diagnostics ? <span className="skeleton-line" /> : primaryRoute ? primaryRoute.interfaceAlias : '-'}
            </div>
            <div className="tile-meta mono">
              {!diagnostics
                ? tr('Чтение таблицы маршрутов...', 'Reading route table...')
                : primaryRoute
                  ? `${tr('Шлюз', 'GW')} ${primaryRoute.nextHop} · ${tr('метрика', 'metric')} ${primaryRoute.totalMetric}`
                  : tr('Нет маршрута 0.0.0.0/0', 'No 0.0.0.0/0 route')}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('lan')}>
            <div className="tile-label">
              <span>{tr('Текущий трафик', 'Live Traffic')}</span>
              <span className="mono">{apps ? `${apps.totalEstablished} ${tr('соед.', 'conn')}` : '-'}</span>
            </div>
            <div className="tile-value mono">
              {traffic ? `↓ ${traffic.downloadMbps.toFixed(1)} ${tr('Мбит/с', 'Mbps')}` : '-'}
            </div>
            <div className="tile-meta mono">
              {traffic
                ? `↑ ${traffic.uploadMbps.toFixed(1)} ${tr('Мбит/с', 'Mbps')} · ${traffic.adapterName}`
                : tr('Нажми, чтобы открыть программы в сети', 'Click to view active network apps')}
            </div>
          </button>
        </div>

        <div className="card" style={{ marginBottom: 14 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">{tr('Что мешает скорости и стабильности', 'Bottlenecks Affecting Speed & Stability')}</h2>
              <div className="card-sub">
                {tr(
                  'Только реальные проверяемые факторы на ПК и в Wi-Fi - без «ускорителей-пустышек»',
                  'Only real verifiable Windows & Wi-Fi bottlenecks - zero placebo tweaks',
                )}
              </div>
            </div>
            <div className="toolbar-group">
              <button className="btn sm" onClick={() => onQuickSaveHistory('before')}>
                {tr('Снимок «До»', 'Save "Before"')}
              </button>
              <button className="btn sm" onClick={() => onQuickSaveHistory('after')}>
                {tr('Снимок «После»', 'Save "After"')}
              </button>
            </div>
          </div>

          {!diagnostics ? (
            <div className="banner">
              <span>{tr('Идёт диагностика адаптера, фильтров, питания Wi-Fi и маршрутов...', 'Checking adapter, NDIS filters, Wi-Fi power, and routes...')}</span>
            </div>
          ) : issues.length === 0 ? (
            <div className="banner ok">
              <span>
                {tr(
                  'Явных системных тормозов на ПК не обнаружено (RSC, Npcap, питание Wi-Fi, P2P-обновления и TCP-стек в порядке).',
                  'No Windows network bottlenecks found (RSC, Npcap, Wi-Fi power, P2P updates, and TCP stack look healthy).',
                )}
              </span>
              <button className="btn sm" onClick={() => onNavigate('adapter')}>
                {tr('Все проверки', 'All Checks')}
              </button>
            </div>
          ) : (
            <div className="check-list">
              {issues.map((check) => (
                <div key={check.id} className={`check-row sev-${check.severity}`}>
                  <div className="check-body">
                    <div className="check-head">
                      <span className={`pill ${check.severity === 'Critical' ? 'crit' : 'warn'}`}>
                        {check.severity === 'Critical' ? tr('Критично', 'Critical') : tr('Внимание', 'Warning')}
                      </span>
                      <span className="check-title">{check.title}</span>
                    </div>
                    <div className="check-summary">{check.summary}</div>
                    {check.recommendation && (
                      <div className="check-advice">
                        {tr('Совет:', 'Tip:')} {check.recommendation}
                      </div>
                    )}
                  </div>
                  {check.canAutoFix && check.fixId && (
                    <div style={{ flexShrink: 0 }}>
                      <button
                        className="btn sm primary"
                        disabled={fixingId === check.fixId}
                        onClick={() => onApplyFix(check.fixId!)}
                      >
                        {fixingId === check.fixId ? tr('Применяю...', 'Applying...') : tr('Исправить', 'Fix')}
                      </button>
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>

        {wifi?.advice && (
          <div className="two-col">
            {wifi.advice.band24 && (
              <div className="card" style={{ cursor: 'pointer' }} onClick={() => onNavigate('wifi')}>
                <div className="card-header" style={{ marginBottom: 6 }}>
                  <h3 className="card-title">{tr('Советник Wi-Fi 2,4 ГГц', 'Wi-Fi Advisor 2.4 GHz')}</h3>
                  <span className={`pill ${wifi.advice.band24.shouldChange ? 'warn' : 'ok'}`}>
                    {wifi.advice.band24.shouldChange ? tr('Рекомендуем сменить', 'Change advised') : tr('Хорошо', 'Good')}
                  </span>
                </div>
                <div style={{ fontSize: 13, color: 'var(--text-sub)' }}>{wifi.advice.band24.summary}</div>
              </div>
            )}
            {wifi.advice.band5 && (
              <div className="card" style={{ cursor: 'pointer' }} onClick={() => onNavigate('wifi')}>
                <div className="card-header" style={{ marginBottom: 6 }}>
                  <h3 className="card-title">{tr('Советник Wi-Fi 5 ГГц', 'Wi-Fi Advisor 5 GHz')}</h3>
                  <span className={`pill ${wifi.advice.band5.shouldChange ? 'warn' : 'ok'}`}>
                    {wifi.advice.band5.shouldChange ? tr('Рекомендуем сменить', 'Change advised') : tr('Хорошо', 'Good')}
                  </span>
                </div>
                <div style={{ fontSize: 13, color: 'var(--text-sub)' }}>{wifi.advice.band5.summary}</div>
              </div>
            )}
          </div>
        )}
      </div>
    </>
  );
};
