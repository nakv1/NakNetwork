import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import {
  FixSnapshot,
  MeasurementComparison,
  MeasurementRecord,
  NetworkEventsReport,
  SystemDiagnosticsReport,
  UiMode,
} from '../types';
import { IconRefresh } from '../components/Icons';

interface Props {
  diagnostics: SystemDiagnosticsReport | null;
  eventsReport: NetworkEventsReport | null;
  eventsLoading: boolean;
  snapshots: FixSnapshot[];
  history: MeasurementRecord[];
  loading: boolean;
  fixingId: string | null;
  isAdmin: boolean;
  uiMode: UiMode;
  onRefresh: () => void;
  onRefreshEvents: () => void;
  onApplyFix: (fixId: string) => void;
  onRollback: (snapshotId: string) => void;
  onRestartAdmin: (pendingFixId?: string) => void;
  onOpenSystemTool: (target: 'location' | 'ncpa') => void;
  onSaveHistory: (label: string, tag: 'before' | 'after') => Promise<void>;
  onDeleteHistory: (id: string) => Promise<void>;
}

export const AdapterView: React.FC<Props> = ({
  diagnostics,
  eventsReport,
  eventsLoading,
  snapshots,
  history,
  loading,
  fixingId,
  isAdmin,
  uiMode,
  onRefresh,
  onRefreshEvents,
  onApplyFix,
  onRollback,
  onRestartAdmin,
  onOpenSystemTool,
  onSaveHistory,
  onDeleteHistory,
}) => {
  const [tab, setTab] = useState<'checks' | 'events' | 'history'>('checks');
  const [newLabel, setNewLabel] = useState('');
  const [beforeId, setBeforeId] = useState('');
  const [afterId, setAfterId] = useState('');
  const [comparison, setComparison] = useState<MeasurementComparison | null>(null);

  useEffect(() => {
    if (history.length >= 2 && !beforeId && !afterId) {
      setAfterId(history[0].id);
      setBeforeId(history[1].id);
    }
  }, [history, beforeId, afterId]);

  const runCompare = async () => {
    if (!beforeId || !afterId || beforeId === afterId) return;
    const res = await bridge.invoke<MeasurementComparison>('history.compare', { beforeId, afterId });
    setComparison(res);
  };

  const totalIncidents = eventsReport?.events.length ?? 0;

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">Адаптер и ПК</h1>
          <div className="page-subtitle">
            {diagnostics?.primaryWifiAdapterDescription || 'Системные проверки сетевого стека Windows и журнал сбоев'}
          </div>
        </div>
        <div className="page-actions">
          <button className="btn" onClick={() => onOpenSystemTool('ncpa')}>
            Адаптеры Windows
          </button>
          <button
            className="btn primary"
            disabled={loading || eventsLoading}
            onClick={() => {
              onRefresh();
              onRefreshEvents();
            }}
          >
            <IconRefresh className={loading || eventsLoading ? 'spin' : undefined} />
            Перепроверить
          </button>
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'checks' ? 'active' : ''}`} onClick={() => setTab('checks')}>
          Проверки и фиксы
        </button>
        <button
          className={`subtab ${tab === 'events' ? 'active' : ''}`}
          onClick={() => {
            setTab('events');
            if (!eventsReport && !eventsLoading) onRefreshEvents();
          }}
        >
          Сбои за 24 ч {totalIncidents > 0 ? `(${totalIncidents})` : ''}
        </button>
        <button className={`subtab ${tab === 'history' ? 'active' : ''}`} onClick={() => setTab('history')}>
          Откаты ({snapshots.filter((s) => !s.isRolledBack).length}) и «До / После»
        </button>
      </div>

      <div className="page-body">
        {tab === 'checks' && (
          <>
            {!isAdmin && diagnostics && diagnostics.availableFixes.length > 0 && (
              <div className="banner warn">
                <span>
                  Для применения сетевых исправлений нужны права администратора. Все изменения сохраняются в журнал откатов.
                </span>
                <button className="btn sm primary" onClick={() => onRestartAdmin()}>
                  Запустить от админа (UAC)
                </button>
              </div>
            )}

            <div className="check-list" style={{ marginBottom: 16 }}>
              {(diagnostics?.checks ?? []).map((check) => {
                const badge =
                  check.severity === 'Critical'
                    ? { text: 'Критично', cls: 'crit' }
                    : check.severity === 'Warning'
                      ? { text: 'Внимание', cls: 'warn' }
                      : check.severity === 'Info'
                        ? { text: 'Инфо', cls: 'info' }
                        : { text: 'OK', cls: 'ok' };

                return (
                  <div key={check.id} className={`check-row sev-${check.severity}`}>
                    <div className="check-body">
                      <div className="check-head">
                        <span className={`pill ${badge.cls}`}>{badge.text}</span>
                        <span className="check-title">{check.title}</span>
                      </div>
                      <div className="check-summary">{check.summary}</div>
                      {check.details && <div className="check-advice">{check.details}</div>}
                      {check.recommendation && (
                        <div className="check-advice" style={{ color: 'var(--text-sub)' }}>
                          Совет: {check.recommendation}
                        </div>
                      )}
                      {uiMode === 'engineer' && Object.keys(check.technicalData).length > 0 && (
                        <div
                          className="mono"
                          style={{
                            marginTop: 7,
                            fontSize: 12,
                            color: 'var(--muted)',
                            display: 'flex',
                            gap: 14,
                            flexWrap: 'wrap',
                          }}
                        >
                          {Object.entries(check.technicalData).map(([k, v]) => (
                            <span key={k}>
                              {k}: {v}
                            </span>
                          ))}
                        </div>
                      )}
                    </div>

                    <div style={{ display: 'flex', gap: 6, flexShrink: 0 }}>
                      {check.category === 'Location' && check.severity !== 'Ok' && (
                        <button className="btn sm" onClick={() => onOpenSystemTool('location')}>
                          Открыть настройки
                        </button>
                      )}
                      {check.canAutoFix && check.fixId && (
                        isAdmin ? (
                          <button
                            className="btn sm primary"
                            disabled={fixingId === check.fixId}
                            onClick={() => onApplyFix(check.fixId!)}
                          >
                            {fixingId === check.fixId ? 'Применяю...' : 'Исправить'}
                          </button>
                        ) : (
                          <button className="btn sm" onClick={() => onRestartAdmin(check.fixId!)}>
                            Исправить (UAC)
                          </button>
                        )
                      )}
                    </div>
                  </div>
                );
              })}
            </div>

            {diagnostics && diagnostics.defaultRoutes.length > 0 && (
              <div className="card">
                <div className="card-header" style={{ marginBottom: 10 }}>
                  <h3 className="card-title">Маршруты выхода в интернет (0.0.0.0/0)</h3>
                  <span className="card-sub">Используется интерфейс с наименьшей метрикой</span>
                </div>
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Метрика</th>
                      <th>Интерфейс</th>
                      <th>Шлюз (NextHop)</th>
                      <th>Тип</th>
                    </tr>
                  </thead>
                  <tbody>
                    {diagnostics.defaultRoutes.map((r, idx) => (
                      <tr key={`${r.interfaceIndex}-${idx}`} className={idx === 0 ? 'row-connected' : ''}>
                        <td className="mono" style={{ fontWeight: 650 }}>{r.totalMetric}</td>
                        <td>{r.interfaceAlias}</td>
                        <td className="mono">{r.nextHop}</td>
                        <td style={{ color: r.isVpnOrTunnel ? 'var(--warn)' : 'var(--ok)' }}>
                          {r.isVpnOrTunnel ? 'VPN / Туннель' : 'Прямой адаптер'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}

        {/* ===== СБОИ СЕТИ ЗА 24 ЧАСА (из журналов Windows) ===== */}
        {tab === 'events' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>Почему пропадал интернет за последние 24 часа</strong>
                <div className="card-sub" style={{ marginTop: 2 }}>
                  {eventsLoading
                    ? 'Читаю журналы Windows (NCSI, System, WLAN-AutoConfig)...'
                    : eventsReport?.summary || 'Нажми «Перепроверить», чтобы прочитать события.'}
                </div>
              </div>
              <button className="btn sm primary" disabled={eventsLoading} onClick={onRefreshEvents}>
                Обновить журнал
              </button>
            </div>

            {eventsReport && (
              <div className="tiles-grid" style={{ marginBottom: 14 }}>
                <div className="tile" style={{ cursor: 'default' }}>
                  <div className="tile-label">Сбои DNS-проверки (NCSI)</div>
                  <div className="tile-value mono" style={{ color: eventsReport.dnsProbeFailuresCount > 0 ? 'var(--warn)' : 'var(--ok)' }}>
                    {eventsReport.dnsProbeFailuresCount}
                  </div>
                  <div className="tile-meta">Причина «Без подключения к Интернету»</div>
                </div>
                <div className="tile" style={{ cursor: 'default' }}>
                  <div className="tile-label">Ошибки драйвера / фильтра</div>
                  <div className="tile-value mono" style={{ color: eventsReport.driverErrorsCount > 0 ? 'var(--crit)' : 'var(--ok)' }}>
                    {eventsReport.driverErrorsCount}
                  </div>
                  <div className="tile-meta">VBoxNetLwf, Realtek, NDIS</div>
                </div>
                <div className="tile" style={{ cursor: 'default' }}>
                  <div className="tile-label">Нехватка TCP/UDP портов</div>
                  <div className="tile-value mono" style={{ color: eventsReport.portExhaustionCount > 0 ? 'var(--warn)' : 'var(--ok)' }}>
                    {eventsReport.portExhaustionCount}
                  </div>
                  <div className="tile-meta">События Tcpip 4231 / 4266</div>
                </div>
                <div className="tile" style={{ cursor: 'default' }}>
                  <div className="tile-label">Отключения Wi-Fi</div>
                  <div className="tile-value mono">{eventsReport.wifiDisconnectsCount}</div>
                  <div className="tile-meta">WLAN-AutoConfig 8002 / 8003</div>
                </div>
              </div>
            )}

            {eventsReport && eventsReport.events.length > 0 ? (
              <div className="check-list">
                {eventsReport.events.map((ev, idx) => (
                  <div
                    key={`${ev.timestampLocal}-${ev.eventId}-${idx}`}
                    className={`check-row sev-${ev.severity === 'crit' ? 'Critical' : ev.severity === 'warn' ? 'Warning' : 'Info'}`}
                  >
                    <div className="check-body">
                      <div className="check-head">
                        <span className="mono" style={{ fontSize: 12, color: 'var(--muted)' }}>{ev.timestampLocal}</span>
                        <span className={`pill ${ev.severity === 'crit' ? 'crit' : ev.severity === 'warn' ? 'warn' : 'info'}`}>
                          {ev.source} #{ev.eventId}
                        </span>
                        <span className="check-title">{ev.title}</span>
                      </div>
                      <div className="check-summary">{ev.explanation}</div>
                    </div>
                  </div>
                ))}
              </div>
            ) : (
              !eventsLoading && (
                <div className="card">
                  <div className="empty-state">За последние 24 часа сетевых сбоев в журналах Windows не найдено.</div>
                </div>
              )
            )}
          </>
        )}

        {tab === 'history' && (
          <>
            <div className="card" style={{ marginBottom: 14 }}>
              <div className="card-header">
                <h3 className="card-title">Журнал применённых исправлений (откат)</h3>
              </div>

              {snapshots.length === 0 ? (
                <div className="empty-state" style={{ padding: '16px 0' }}>
                  Применённых исправлений пока нет.
                </div>
              ) : (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Дата</th>
                      <th>Исправление</th>
                      <th>Статус</th>
                      <th>Действие</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[...snapshots].reverse().map((s) => (
                      <tr key={s.snapshotId}>
                        <td className="mono">{new Date(s.createdUtc).toLocaleString()}</td>
                        <td>{s.fixTitle}</td>
                        <td>{s.isRolledBack ? 'Откачено' : 'Активно'}</td>
                        <td>
                          {!s.isRolledBack && (
                            <button
                              className="btn sm"
                              disabled={fixingId === s.snapshotId}
                              onClick={() => onRollback(s.snapshotId)}
                            >
                              {fixingId === s.snapshotId ? 'Откат...' : 'Откатить'}
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            <div className="card">
              <div className="card-header">
                <h3 className="card-title">История замеров «До / После»</h3>
              </div>

              <div className="table-toolbar" style={{ marginBottom: 12 }}>
                <div className="toolbar-group">
                  <input
                    className="text-input"
                    style={{ width: 260 }}
                    value={newLabel}
                    onChange={(e) => setNewLabel(e.target.value)}
                    placeholder="Подпись (напр. После отвязки VirtualBox)"
                  />
                  <button
                    className="btn"
                    onClick={async () => {
                      await onSaveHistory(newLabel || 'Замер До', 'before');
                      setNewLabel('');
                    }}
                  >
                    Сохранить «До»
                  </button>
                  <button
                    className="btn primary"
                    onClick={async () => {
                      await onSaveHistory(newLabel || 'Замер После', 'after');
                      setNewLabel('');
                    }}
                  >
                    Сохранить «После»
                  </button>
                </div>
              </div>

              {history.length >= 2 && (
                <div className="table-toolbar" style={{ marginBottom: 12 }}>
                  <div className="toolbar-group">
                    <span className="card-sub">Сравнить:</span>
                    <select className="text-input" value={beforeId} onChange={(e) => setBeforeId(e.target.value)}>
                      {history.map((r) => (
                        <option key={r.id} value={r.id}>
                          {r.label} ({new Date(r.timestampUtc).toLocaleTimeString()})
                        </option>
                      ))}
                    </select>
                    <span className="card-sub">{'->'}</span>
                    <select className="text-input" value={afterId} onChange={(e) => setAfterId(e.target.value)}>
                      {history.map((r) => (
                        <option key={r.id} value={r.id}>
                          {r.label} ({new Date(r.timestampUtc).toLocaleTimeString()})
                        </option>
                      ))}
                    </select>
                    <button className="btn sm primary" onClick={runCompare}>
                      Показать разницу
                    </button>
                  </div>
                </div>
              )}

              {comparison && (
                <div style={{ marginBottom: 14 }}>
                  <div className="banner ok" style={{ marginBottom: 8 }}>
                    <span>{comparison.summary}</span>
                  </div>
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Показатель</th>
                        <th>До ({comparison.before.label})</th>
                        <th>После ({comparison.after.label})</th>
                        <th>Разница</th>
                      </tr>
                    </thead>
                    <tbody>
                      {comparison.items.map((item) => (
                        <tr key={item.metric}>
                          <td>{item.metric}</td>
                          <td className="mono">{item.beforeText}</td>
                          <td className="mono">{item.afterText}</td>
                          <td
                            className="mono"
                            style={{
                              fontWeight: 650,
                              color:
                                item.improved === true
                                  ? 'var(--ok)'
                                  : item.improved === false
                                    ? 'var(--crit)'
                                    : 'var(--muted)',
                            }}
                          >
                            {item.deltaText}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}

              {history.length === 0 ? (
                <div className="empty-state" style={{ padding: '16px 0' }}>
                  Сохранённых замеров пока нет.
                </div>
              ) : (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Время</th>
                      <th>Название</th>
                      <th>Wi-Fi</th>
                      <th>Оценка ПК</th>
                      <th>Скорость / Пинг</th>
                      <th></th>
                    </tr>
                  </thead>
                  <tbody>
                    {history.map((r) => (
                      <tr key={r.id}>
                        <td className="mono">{new Date(r.timestampUtc).toLocaleString()}</td>
                        <td style={{ fontWeight: 500 }}>{r.label}</td>
                        <td className="mono">
                          {r.wifiSsid ? `${r.wifiSsid} (${r.wifiRssiDbm ?? '-'} dBm)` : '-'}
                        </td>
                        <td className="mono">{r.healthScore != null ? `${r.healthScore}/100` : '-'}</td>
                        <td className="mono">
                          {r.downloadMbps != null ? `${r.downloadMbps} Мбит/с` : '-'}
                          {r.uploadMbps != null ? ` / ↑${r.uploadMbps}` : ''}
                          {r.idlePingMs != null ? ` · ${r.idlePingMs} мс` : ''}
                        </td>
                        <td>
                          <button className="btn sm" onClick={() => onDeleteHistory(r.id)}>
                            Удалить
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </>
        )}
      </div>
    </>
  );
};
