import React from 'react';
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
  isAdmin: boolean;
  onRefreshAll: () => void;
  onNavigate: (section: NavSection) => void;
  onApplyFix: (fixId: string) => void;
  onRestartAdmin: (section: NavSection, pendingFixId?: string) => void;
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
  isAdmin,
  onRefreshAll,
  onNavigate,
  onApplyFix,
  onRestartAdmin,
  onExportReport,
  onQuickSaveHistory,
  onCopySummary,
}) => {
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
      `NakNetwork - краткий отчёт по сети (${new Date().toLocaleString('ru-RU')})`,
      `ПК: ${diagnostics?.machineName ?? '-'} | Адаптер: ${diagnostics?.primaryWifiAdapterDescription || iface?.description || '-'}`,
    ];
    if (connectedNet) {
      lines.push(
        `Wi-Fi: ${connectedNet.ssid || '<Скрытая>'} | ${connectedNet.band === 'Band5GHz' ? '5 ГГц' : '2,4 ГГц'} | Канал ${connectedNet.channel} (${connectedNet.channelWidthMhz} МГц) | Сигнал ${connectedNet.rssiDbm} dBm (${connectedNet.signalQuality}%) | Линк ${iface ? `${Math.round(iface.rxRateMbps)}/${Math.round(iface.txRateMbps)}` : '-'} Мбит/с`
      );
    }
    if (diagnostics) {
      lines.push(`Состояние ПК и адаптера: ${diagnostics.healthScore}/100 - ${diagnostics.overallSummary}`);
      if (primaryRoute) {
        lines.push(`Основной маршрут: ${primaryRoute.interfaceAlias} (шлюз ${primaryRoute.nextHop}, метрика ${primaryRoute.totalMetric}${primaryRoute.isVpnOrTunnel ? ', VPN/туннель' : ''})`);
      }
      if (issues.length > 0) {
        lines.push('Найденные проблемы:');
        for (const item of issues) {
          lines.push(`- ${item.title}: ${item.summary}`);
        }
      }
    }
    if (wifi?.advice) {
      if (wifi.advice.band24) lines.push(`Совет по 2,4 ГГц: ${wifi.advice.band24.summary}`);
      if (wifi.advice.band5) lines.push(`Совет по 5 ГГц: ${wifi.advice.band5.summary}`);
    }
    return lines.join('\n');
  };

  return (
    <>
      <div className="page-header" style={{ paddingBottom: 16 }}>
        <div className="page-title-block">
          <h1 className="page-title">Обзор сети</h1>
          <div className="page-subtitle">
            {diagnostics
              ? `${diagnostics.machineName} · ${diagnostics.primaryWifiAdapterDescription || 'Сетевой адаптер'}`
              : 'Проверка состояния Wi-Fi, адаптера Windows и маршрутов'}
          </div>
        </div>
        <div className="page-actions">
          <button
            className="btn"
            title="Скопировать понятный текстовый отчёт для техподдержки или друга"
            onClick={() => onCopySummary(buildTextSummary())}
          >
            Скопировать текст
          </button>
          <button className="btn" onClick={onExportReport}>
            <IconExport />
            JSON
          </button>
          <button className="btn primary" disabled={loading} onClick={onRefreshAll}>
            <IconRefresh className={loading ? 'spin' : undefined} />
            Обновить всё
          </button>
        </div>
      </div>

      <div className="page-body">
        {/* 4 главные кликабельные плитки (в логике NakClean) */}
        <div className="tiles-grid">
          <button className="tile" onClick={() => onNavigate('wifi')}>
            <div className="tile-label">
              <span>Wi-Fi подключение</span>
              <span className="mono">{connectedNet ? `${connectedNet.rssiDbm} dBm` : '-'}</span>
            </div>
            <div className="tile-value">
              {iface?.connectedSsid || (loading ? 'Проверка...' : 'Не подключено')}
            </div>
            <div className="tile-meta mono" title={connectedNet ? `${connectedNet.band === 'Band5GHz' ? '5 ГГц' : '2,4 ГГц'} · Кан. ${connectedNet.channel} (${connectedNet.channelWidthMhz} МГц) · ${iface?.rxRateMbps ?? '-'} Мбит/с` : ''}>
              {connectedNet
                ? `${connectedNet.band === 'Band5GHz' ? '5 ГГц' : '2,4 ГГц'} · К${connectedNet.channel} · ${iface ? Math.round(iface.rxRateMbps) : '-'} Мбит/с`
                : `Сетей в эфире: ${wifi?.scan.networks.length ?? 0}`}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('adapter')}>
            <div className="tile-label">
              <span>Состояние ПК и адаптера</span>
              {!diagnostics ? (
                <span className="pill">Проверка...</span>
              ) : (
                <span className={`pill ${issues.length === 0 ? 'ok' : issues.some((i) => i.severity === 'Critical') ? 'crit' : 'warn'}`}>
                  {issues.length === 0 ? 'Чисто' : `Найдено: ${issues.length}`}
                </span>
              )}
            </div>
            <div className="tile-value mono" style={{ color: healthColor }}>
              {healthScore != null ? `${healthScore} / 100` : <span className="skeleton-line" />}
            </div>
            <div className="tile-meta" title={diagnostics?.overallSummary || ''}>
              {diagnostics?.overallSummary || 'Идёт проверка сетевого стека...'}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('adapter')}>
            <div className="tile-label">
              <span>Маршрут в интернет</span>
              {!diagnostics ? (
                <span className="pill">Проверка...</span>
              ) : primaryRoute?.isVpnOrTunnel ? (
                <span className="pill warn">Через VPN</span>
              ) : (
                <span className="pill ok">Напрямую</span>
              )}
            </div>
            <div className="tile-value">
              {!diagnostics ? <span className="skeleton-line" /> : primaryRoute ? primaryRoute.interfaceAlias : '-'}
            </div>
            <div className="tile-meta mono">
              {!diagnostics
                ? 'Чтение таблицы маршрутов...'
                : primaryRoute
                  ? `Шлюз ${primaryRoute.nextHop} · метрика ${primaryRoute.totalMetric}`
                  : 'Маршрут 0.0.0.0/0 не определён'}
            </div>
          </button>

          <button className="tile" onClick={() => onNavigate('lan')}>
            <div className="tile-label">
              <span>Текущий трафик</span>
              <span className="mono">{apps ? `${apps.totalEstablished} соед.` : ''}</span>
            </div>
            <div className="tile-value mono">
              {traffic ? `↓ ${traffic.downloadMbps.toFixed(1)} Мбит/с` : '-'}
            </div>
            <div className="tile-meta mono">
              {traffic
                ? `↑ ${traffic.uploadMbps.toFixed(1)} Мбит/с · ${traffic.adapterName}`
                : 'Активные программы в сети'}
            </div>
          </button>
        </div>

        {/* Главный блок: что реально мешает скорости */}
        <div className="card" style={{ marginBottom: 14 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">Что мешает скорости и стабильности</h2>
              <div className="card-sub">
                Только реальные проверяемые факторы на ПК и в Wi-Fi - без «ускорителей-пустышек»
              </div>
            </div>
            <div className="toolbar-group">
              <button className="btn sm" onClick={() => onQuickSaveHistory('before')}>
                Снимок «До»
              </button>
              <button className="btn sm" onClick={() => onQuickSaveHistory('after')}>
                Снимок «После»
              </button>
            </div>
          </div>

          {!diagnostics ? (
            <div className="banner" style={{ marginBottom: 0 }}>
              <span>Идёт диагностика адаптера, фильтров, питания Wi-Fi и маршрутов...</span>
            </div>
          ) : issues.length === 0 ? (
            <div className="banner ok" style={{ marginBottom: 0 }}>
              <span>
                На этом ПК критических сетевых проблем и предупреждений не обнаружено.
              </span>
              <button className="btn sm" onClick={() => onNavigate('adapter')}>
                Все проверки
              </button>
            </div>
          ) : (
            <div className="check-list">
              {issues.map((check) => (
                <div key={check.id} className={`check-row sev-${check.severity}`}>
                  <div className="check-body">
                    <div className="check-head">
                      <span className={`pill ${check.severity === 'Critical' ? 'crit' : 'warn'}`}>
                        {check.severity === 'Critical' ? 'Критично' : 'Внимание'}
                      </span>
                      <span className="check-title">{check.title}</span>
                    </div>
                    <div className="check-summary">{check.summary}</div>
                    {check.recommendation && (
                      <div className="check-advice">Совет: {check.recommendation}</div>
                    )}
                  </div>
                  {check.canAutoFix && check.fixId && (
                    <div style={{ flexShrink: 0 }}>
                      {isAdmin ? (
                        <button
                          className="btn sm primary"
                          disabled={fixingId === check.fixId}
                          onClick={() => onApplyFix(check.fixId!)}
                        >
                          {fixingId === check.fixId ? 'Применяю...' : 'Исправить'}
                        </button>
                      ) : (
                        <button
                          className="btn sm"
                          onClick={() => onRestartAdmin('adapter', check.fixId!)}
                        >
                          Исправить (UAC)
                        </button>
                      )}
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Быстрая сводка по каналам Wi-Fi */}
        {wifi?.advice && (
          <div className="two-col">
            <div className="card">
              <div className="card-header" style={{ marginBottom: 6 }}>
                <h3 className="card-title">Советник Wi-Fi 2,4 ГГц</h3>
                <span className={`pill ${wifi.advice.band24?.shouldChange ? 'warn' : 'ok'}`}>
                  {wifi.advice.band24?.shouldChange ? 'Рекомендуем сменить' : 'Хорошо'}
                </span>
              </div>
              <div style={{ fontSize: 12.5, color: 'var(--text-sub)' }}>
                {wifi.advice.band24?.summary || 'Нет сетей 2,4 ГГц.'}
              </div>
            </div>

            <div className="card">
              <div className="card-header" style={{ marginBottom: 6 }}>
                <h3 className="card-title">Советник Wi-Fi 5 ГГц</h3>
                <span className={`pill ${wifi.advice.band5?.shouldChange ? 'warn' : 'ok'}`}>
                  {wifi.advice.band5?.shouldChange ? 'Рекомендуем сменить' : 'Хорошо'}
                </span>
              </div>
              <div style={{ fontSize: 12.5, color: 'var(--text-sub)' }}>
                {wifi.advice.band5?.summary || 'Нет сетей 5 ГГц.'}
              </div>
            </div>
          </div>
        )}
      </div>
    </>
  );
};
