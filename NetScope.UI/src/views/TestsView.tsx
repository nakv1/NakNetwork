import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import {
  BufferbloatResult,
  LineCheckResult,
  MeasurementRecord,
  MtrResult,
  SpeedTestResult,
} from '../types';
import { IconRefresh } from '../components/Icons';

interface Props {
  gatewayIp?: string;
  history: MeasurementRecord[];
  onSaveSpeedSnapshot: (label: string, tag: 'before' | 'after') => Promise<void>;
  onDeleteHistory: (id: string) => Promise<void>;
}

type TestTab = 'line' | 'speed' | 'mtr' | 'bufferbloat' | 'history';

function fmtMs(val?: number | null): string {
  return val != null ? `${val.toFixed(1)} мс` : '-';
}

export const TestsView: React.FC<Props> = ({
  gatewayIp,
  history,
  onSaveSpeedSnapshot,
  onDeleteHistory,
}) => {
  const [tab, setTab] = useState<TestTab>('line');
  const [beforeId, setBeforeId] = useState<string>('');
  const [afterId, setAfterId] = useState<string>('');

  // 1. Быстрая проверка линии
  const [lineRunning, setLineRunning] = useState(false);
  const [lineResult, setLineResult] = useState<LineCheckResult | null>(null);

  // 2. Скорость (Speedtest)
  const [speedRunning, setSpeedRunning] = useState(false);
  const [speedResult, setSpeedResult] = useState<SpeedTestResult | null>(null);

  // 3. MTR
  const [mtrHost, setMtrHost] = useState('1.1.1.1');
  const [mtrRounds, setMtrRounds] = useState(5);
  const [mtrRunning, setMtrRunning] = useState(false);
  const [mtrResult, setMtrResult] = useState<MtrResult | null>(null);

  // 4. Bufferbloat
  const [bbHost, setBbHost] = useState('1.1.1.1');
  const [bbSeconds, setBbSeconds] = useState(6);
  const [bbRunning, setBbRunning] = useState(false);
  const [bbResult, setBbResult] = useState<BufferbloatResult | null>(null);

  useEffect(() => {
    return bridge.on<MtrResult>('mtr.progress', (snap) => {
      setMtrResult(snap);
    });
  }, []);

  const runLineCheck = async () => {
    setLineRunning(true);
    try {
      const res = await bridge.invoke<LineCheckResult>('network.lineCheck');
      setLineResult(res);
    } finally {
      setLineRunning(false);
    }
  };

  const runSpeedTest = async () => {
    setSpeedRunning(true);
    try {
      const res = await bridge.invoke<SpeedTestResult>('network.speedtest', {
        downloadSeconds: 5,
        uploadSeconds: 4,
      });
      setSpeedResult(res);
    } finally {
      setSpeedRunning(false);
    }
  };

  const runMtr = async () => {
    setMtrRunning(true);
    setMtrResult(null);
    try {
      const res = await bridge.invoke<MtrResult>('network.mtr.start', {
        targetHost: mtrHost.trim() || '1.1.1.1',
        maxHops: 20,
        rounds: mtrRounds,
        resolveHostnames: true,
      });
      setMtrResult(res);
    } catch (err) {
      setMtrResult({
        timestampUtc: new Date().toISOString(),
        targetHost: mtrHost,
        resolvedIp: '',
        roundsCompleted: 0,
        totalRounds: mtrRounds,
        reachedDestination: false,
        hops: [],
        verdict: '',
        errorMessage: err instanceof Error ? err.message : String(err),
      });
    } finally {
      setMtrRunning(false);
    }
  };

  const stopMtr = async () => {
    try {
      await bridge.invoke('network.mtr.cancel');
    } catch {
      // ignore
    }
  };

  const runBufferbloat = async () => {
    setBbRunning(true);
    try {
      const res = await bridge.invoke<BufferbloatResult>('network.bufferbloat', {
        pingTarget: bbHost.trim() || '1.1.1.1',
        loadDurationSeconds: bbSeconds,
        parallelStreams: 3,
      });
      setBbResult(res);
    } finally {
      setBbRunning(false);
    }
  };

  const gradeClass = (g: string) => {
    if (g === 'A+' || g === 'A') return 'ok';
    if (g === 'B' || g === 'C') return 'warn';
    if (g === 'D' || g === 'F') return 'crit';
    return '';
  };

  const defaultLineSteps = [
    { id: 'pc', title: '1. Этот ПК и Wi-Fi', status: 'idle', metric: '-', detail: 'Адаптер, линк и сигнал' },
    { id: 'router', title: '2. Домашний роутер', status: 'idle', metric: gatewayIp || '-', detail: 'Пинг и потери до шлюза' },
    { id: 'dns', title: '3. DNS (сайты)', status: 'idle', metric: '-', detail: 'Скорость ответа DNS' },
    { id: 'internet', title: '4. Выход в интернет', status: 'idle', metric: '-', detail: 'Связь с внешним сервером' },
  ];

  const visibleSteps = lineResult?.steps ?? defaultLineSteps;

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">Тесты линии</h1>
          <div className="page-subtitle">
            Быстрая диагностика цепочки до интернета, скорость, живая трассировка MTR и просадка под нагрузкой
          </div>
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'line' ? 'active' : ''}`} onClick={() => setTab('line')}>
          Проверка линии
        </button>
        <button className={`subtab ${tab === 'speed' ? 'active' : ''}`} onClick={() => setTab('speed')}>
          Скорость
        </button>
        <button className={`subtab ${tab === 'mtr' ? 'active' : ''}`} onClick={() => setTab('mtr')}>
          MTR
        </button>
        <button className={`subtab ${tab === 'bufferbloat' ? 'active' : ''}`} onClick={() => setTab('bufferbloat')}>
          Bufferbloat
        </button>
        <button className={`subtab ${tab === 'history' ? 'active' : ''}`} onClick={() => setTab('history')}>
          До / После ({history.length})
        </button>
      </div>

      <div className="page-body">
        {/* ===== 1. БЫСТРАЯ ПРОВЕРКА ЛИНИИ В 1 КЛИК ===== */}
        {tab === 'line' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>{'Быстрая проверка цепочки «ПК -> Роутер -> DNS -> Интернет»'}</strong>
                <div className="card-sub">
                  За 4-6 секунд показывает, на каком участке проблема - в Wi-Fi, в роутере, в DNS или у провайдера.
                </div>
              </div>
              <button className="btn primary" disabled={lineRunning} onClick={runLineCheck}>
                <IconRefresh className={lineRunning ? 'spin' : undefined} />
                {lineRunning ? 'Проверяю линию...' : 'Проверить линию'}
              </button>
            </div>

            <div className="line-chain">
              {visibleSteps.map((st) => (
                <div key={st.id} className={`line-node status-${st.status}`}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 6 }}>
                    <span style={{ fontSize: 12, fontWeight: 600, color: 'var(--text-sub)' }}>{st.title}</span>
                    {st.status !== 'idle' && (
                      <span
                        className="mono"
                        style={{
                          fontSize: 11,
                          fontWeight: 600,
                          color:
                            st.status === 'ok'
                              ? 'var(--ok)'
                              : st.status === 'warn'
                                ? 'var(--warn)'
                                : 'var(--crit)',
                        }}
                      >
                        {st.status === 'ok' ? 'OK' : st.status === 'warn' ? 'Внимание' : 'Сбой'}
                      </span>
                    )}
                  </div>
                  <div className="mono" style={{ fontSize: 18, fontWeight: 650, color: 'var(--text)' }}>
                    {st.metric}
                  </div>
                  <div style={{ fontSize: 12, color: 'var(--muted)' }}>{st.detail}</div>
                </div>
              ))}
            </div>

            {lineResult && (
              <div className={`banner ${lineResult.overallStatus === 'ok' ? 'ok' : lineResult.overallStatus === 'warn' ? 'warn' : 'crit'}`}>
                <span><strong>Итог:</strong> {lineResult.verdict}</span>
              </div>
            )}

            <div className="two-col" style={{ marginTop: 14 }}>
              <div className="card">
                <div className="card-header" style={{ marginBottom: 6 }}>
                  <h3 className="card-title">Замер реальной скорости</h3>
                  <button className="btn sm" onClick={() => setTab('speed')}>Открыть</button>
                </div>
                <div className="card-sub">
                  Приём (Download), отдача (Upload) и пинг прямо внутри программы с сохранением в «До / После».
                </div>
              </div>

              <div className="card">
                <div className="card-header" style={{ marginBottom: 6 }}>
                  <h3 className="card-title">Углублённые инструменты</h3>
                  <div className="toolbar-group">
                    <button className="btn sm" onClick={() => setTab('mtr')}>MTR</button>
                    <button className="btn sm" onClick={() => setTab('bufferbloat')}>Bufferbloat</button>
                  </div>
                </div>
                <div className="card-sub">
                  Трассировка потерь по узлам провайдера, сравнение DNS и тест просадки пинга под нагрузкой.
                </div>
              </div>
            </div>
          </>
        )}

        {/* ===== 2. СКОРОСТЬ (SPEEDTEST) ===== */}
        {tab === 'speed' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>Замер скорости канала (Download / Upload / Пинг)</strong>
                <div className="card-sub">
                  Многопоточный замер через Cloudflare / Hetzner (около 10 секунд).
                </div>
              </div>
              <div className="toolbar-group">
                {speedResult && !speedResult.errorMessage && (
                  <button
                    className="btn"
                    onClick={() => void onSaveSpeedSnapshot(`Скорость ${speedResult.downloadMbps ?? '-'} Мбит/с`, 'after')}
                  >
                    Сохранить в «До / После»
                  </button>
                )}
                <button className="btn primary" disabled={speedRunning} onClick={runSpeedTest}>
                  <IconRefresh className={speedRunning ? 'spin' : undefined} />
                  {speedRunning ? 'Идёт замер (~10 с)...' : 'Замерить скорость'}
                </button>
              </div>
            </div>

            {speedResult?.errorMessage && (
              <div className="banner crit">
                <span>{speedResult.errorMessage}</span>
              </div>
            )}

            <div className="tiles-grid">
              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">Скачивание (Download)</div>
                <div className="tile-value mono" style={{ fontSize: 26, color: 'var(--accent-text)' }}>
                  {speedResult?.downloadMbps != null ? `${speedResult.downloadMbps.toFixed(1)} Мбит/с` : '-'}
                </div>
                <div className="tile-meta mono">
                  {speedResult ? `${(speedResult.downloadBytes / 1_048_576).toFixed(1)} МБ передано` : 'Нажми «Замерить скорость»'}
                </div>
              </div>

              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">Отдача (Upload)</div>
                <div className="tile-value mono" style={{ fontSize: 26 }}>
                  {speedResult?.uploadMbps != null ? `${speedResult.uploadMbps.toFixed(1)} Мбит/с` : '-'}
                </div>
                <div className="tile-meta mono">
                  {speedResult ? `${(speedResult.uploadBytes / 1_048_576).toFixed(1)} МБ отправлено` : 'Проверка отдачи канала'}
                </div>
              </div>

              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">Пинг</div>
                <div className="tile-value mono" style={{ fontSize: 26 }}>
                  {fmtMs(speedResult?.pingMs)}
                </div>
                <div className="tile-meta">{speedResult?.probeMethod ?? 'ICMP / HTTP'}</div>
              </div>

              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">Джиттер (разброс)</div>
                <div className="tile-value mono" style={{ fontSize: 26 }}>
                  {fmtMs(speedResult?.jitterMs)}
                </div>
                <div className="tile-meta">Чем ниже, тем ровнее связь</div>
              </div>
            </div>

            {speedResult && !speedResult.errorMessage && (
              <div className="banner ok">
                <span>{speedResult.verdict}</span>
              </div>
            )}
          </>
        )}

        {/* ===== 3. MTR ===== */}
        {tab === 'mtr' && (
          <>
            <div className="table-toolbar" style={{ marginBottom: 12 }}>
              <div className="toolbar-group">
                <input
                  className="text-input mono"
                  style={{ width: 200 }}
                  value={mtrHost}
                  onChange={(e) => setMtrHost(e.target.value)}
                  placeholder="IP или домен"
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' && !mtrRunning) void runMtr();
                  }}
                />
                <select
                  className="text-input"
                  value={mtrRounds}
                  onChange={(e) => setMtrRounds(Number(e.target.value))}
                >
                  <option value={3}>3 раунда</option>
                  <option value={5}>5 раундов</option>
                  <option value={10}>10 раундов</option>
                </select>
                {!mtrRunning ? (
                  <button className="btn primary" onClick={runMtr}>
                    Запустить MTR
                  </button>
                ) : (
                  <button className="btn danger" onClick={stopMtr}>
                    Остановить
                  </button>
                )}
              </div>

              <div className="toolbar-group">
                <span className="card-sub">Цели:</span>
                {['1.1.1.1', '8.8.8.8', 'ya.ru', ...(gatewayIp ? [gatewayIp] : [])].map((preset) => (
                  <button key={preset} className="btn sm" onClick={() => setMtrHost(preset)}>
                    {preset === gatewayIp ? `Роутер (${preset})` : preset}
                  </button>
                ))}
              </div>
            </div>

            {mtrResult?.errorMessage && (
              <div className="banner crit">
                <span>{mtrResult.errorMessage}</span>
              </div>
            )}

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>IP адрес</th>
                    <th>Потери</th>
                    <th>Отпр.</th>
                    <th>Последн.</th>
                    <th>Мин.</th>
                    <th>Средн.</th>
                    <th>Макс.</th>
                    <th>Джиттер</th>
                    <th>Имя узла</th>
                  </tr>
                </thead>
                <tbody>
                  {(mtrResult?.hops ?? []).map((h) => (
                    <tr key={h.hop} className={h.isDestination ? 'row-connected' : ''}>
                      <td className="mono" style={{ color: 'var(--muted)' }}>{h.hop}</td>
                      <td className="mono" style={{ fontWeight: h.isDestination ? 650 : 500 }}>{h.ipAddress}</td>
                      <td
                        className="mono"
                        style={{
                          color:
                            h.lossPercent === 0
                              ? 'var(--ok)'
                              : h.lossPercent < 20
                                ? 'var(--warn)'
                                : 'var(--crit)',
                        }}
                      >
                        {h.lossPercent.toFixed(1)}%
                      </td>
                      <td className="mono">{h.sent}</td>
                      <td className="mono">{fmtMs(h.lastMs)}</td>
                      <td className="mono">{fmtMs(h.minMs)}</td>
                      <td className="mono" style={{ fontWeight: 600 }}>{fmtMs(h.avgMs)}</td>
                      <td className="mono">{fmtMs(h.maxMs)}</td>
                      <td className="mono">{fmtMs(h.jitterMs)}</td>
                      <td style={{ color: 'var(--text-sub)' }}>{h.hostname || '-'}</td>
                    </tr>
                  ))}
                  {(!mtrResult || mtrResult.hops.length === 0) && (
                    <tr>
                      <td colSpan={10}>
                        <div className="empty-state" style={{ padding: '22px 16px' }}>
                          {mtrRunning
                            ? `Опрос узлов до ${mtrHost}...`
                            : 'Нажми «Запустить MTR», чтобы увидеть каждый узел маршрута, пинг и точку начала потерь пакетов.'}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>

            {mtrResult?.verdict && (
              <div className="banner" style={{ marginTop: 12 }}>
                <span><strong>Вывод:</strong> {mtrResult.verdict}</span>
              </div>
            )}
          </>
        )}

        {/* ===== 4. BUFFERBLOAT ===== */}
        {tab === 'bufferbloat' && (
          <>
            <div className="table-toolbar" style={{ marginBottom: 12 }}>
              <div className="toolbar-group">
                <span className="card-sub">Цель пинга:</span>
                <input
                  className="text-input mono"
                  style={{ width: 165 }}
                  value={bbHost}
                  onChange={(e) => setBbHost(e.target.value)}
                />
                <select
                  className="text-input"
                  value={bbSeconds}
                  onChange={(e) => setBbSeconds(Number(e.target.value))}
                >
                  <option value={5}>5 сек</option>
                  <option value={6}>6 сек</option>
                  <option value={10}>10 сек</option>
                </select>
                <button className="btn primary" disabled={bbRunning} onClick={runBufferbloat}>
                  <IconRefresh className={bbRunning ? 'spin' : undefined} />
                  {bbRunning ? 'Идёт замер под нагрузкой...' : 'Проверить Bufferbloat'}
                </button>
              </div>
            </div>

            {bbResult?.errorMessage && (
              <div className="banner crit">
                <span>{bbResult.errorMessage}</span>
              </div>
            )}

            {bbResult && !bbResult.errorMessage ? (
              <>
                <div className="card" style={{ marginBottom: 12 }}>
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 16 }}>
                    <div>
                      <div style={{ fontSize: 13.5, color: 'var(--text)' }}>{bbResult.verdict}</div>
                      <div className="card-sub" style={{ marginTop: 5 }}>
                        Метод: {bbResult.probeMethod} · Нагрузка ~{bbResult.estimatedDownloadMbps ?? '-'} Мбит/с
                      </div>
                    </div>
                    <div
                      className={`pill ${gradeClass(bbResult.grade)}`}
                      style={{ fontSize: 26, fontWeight: 700, padding: '8px 18px', borderRadius: 10 }}
                    >
                      {bbResult.grade}
                    </div>
                  </div>
                </div>

                <div className="two-col">
                  <div className="card">
                    <h3 className="card-title" style={{ marginBottom: 8 }}>В покое</h3>
                    <div className="detail-grid" style={{ marginTop: 0 }}>
                      <div>
                        <div className="kv-label">Средний пинг</div>
                        <div className="kv-val mono" style={{ fontSize: 17 }}>{fmtMs(bbResult.idlePingAvgMs)}</div>
                      </div>
                      <div>
                        <div className="kv-label">Мин / Макс</div>
                        <div className="kv-val mono">
                          {fmtMs(bbResult.idlePingMinMs)} / {fmtMs(bbResult.idlePingMaxMs)}
                        </div>
                      </div>
                      <div>
                        <div className="kv-label">Джиттер</div>
                        <div className="kv-val mono">{fmtMs(bbResult.idleJitterMs)}</div>
                      </div>
                    </div>
                  </div>

                  <div className="card">
                    <h3 className="card-title" style={{ marginBottom: 8 }}>Под нагрузкой</h3>
                    <div className="detail-grid" style={{ marginTop: 0 }}>
                      <div>
                        <div className="kv-label">Средний пинг</div>
                        <div className="kv-val mono" style={{ fontSize: 17 }}>{fmtMs(bbResult.loadedPingAvgMs)}</div>
                      </div>
                      <div>
                        <div className="kv-label">Прирост / Пик</div>
                        <div className="kv-val mono" style={{ color: 'var(--warn)' }}>
                          +{fmtMs(bbResult.latencyIncreaseMs)} (+{fmtMs(bbResult.peakIncreaseMs)})
                        </div>
                      </div>
                      <div>
                        <div className="kv-label">Джиттер</div>
                        <div className="kv-val mono">{fmtMs(bbResult.loadedJitterMs)}</div>
                      </div>
                    </div>
                  </div>
                </div>
              </>
            ) : (
              !bbRunning && (
                <div className="card">
                  <div className="empty-state" style={{ padding: '22px 16px' }}>
                    Проверяет, насколько растёт пинг при скачивании файлов. Помогает понять, нужен ли QoS / SQM на роутере.
                  </div>
                </div>
              )
            )}
          </>
        )}

        {/* ===== 5. СРАВНЕНИЕ ЗАМЕРОВ «ДО / ПОСЛЕ» ===== */}
        {tab === 'history' && (() => {
          const recBefore = history.find((h) => h.id === beforeId) ?? history[history.length - 1] ?? null;
          const recAfter = history.find((h) => h.id === afterId) ?? history[0] ?? null;
          const canCompare = Boolean(recBefore && recAfter && recBefore.id !== recAfter.id);

          const fmtDelta = (a?: number | null, b?: number | null, unit = '', lowerBetter = false) => {
            if (a == null || b == null) return { text: '-', cls: '' };
            const diff = b - a;
            if (Math.abs(diff) < 0.05) return { text: 'без изменений', cls: '' };
            const better = lowerBetter ? diff < 0 : diff > 0;
            const sign = diff > 0 ? '+' : '';
            return {
              text: `${sign}${diff.toFixed(1)}${unit}`,
              cls: better ? 'ok' : 'crit',
            };
          };

          return (
            <>
              <div className="banner" style={{ marginBottom: 14 }}>
                <div>
                  <strong>Сравнение «До / После»</strong>
                  <div className="card-sub">
                    Сохраняй замеры до и после смены канала, DNS или настроек адаптера, чтобы видеть честную разницу.
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 8 }}>
                  <button className="btn" onClick={() => void onSaveSpeedSnapshot('Замер До', 'before')}>
                    Сохранить «До»
                  </button>
                  <button className="btn primary" onClick={() => void onSaveSpeedSnapshot('Замер После', 'after')}>
                    Сохранить «После»
                  </button>
                </div>
              </div>

              {canCompare && recBefore && recAfter && (
                <div className="card" style={{ marginBottom: 14 }}>
                  <div className="card-header">
                    <h3 className="card-title">Сравнение двух снимков</h3>
                    <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                      <select
                        className="text-input"
                        value={recBefore.id}
                        onChange={(e) => setBeforeId(e.target.value)}
                      >
                        {history.map((h) => (
                          <option key={h.id} value={h.id}>
                            До: {h.label} ({new Date(h.timestampUtc).toLocaleTimeString('ru-RU')})
                          </option>
                        ))}
                      </select>
                      <select
                        className="text-input"
                        value={recAfter.id}
                        onChange={(e) => setAfterId(e.target.value)}
                      >
                        {history.map((h) => (
                          <option key={h.id} value={h.id}>
                            После: {h.label} ({new Date(h.timestampUtc).toLocaleTimeString('ru-RU')})
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div className="table-wrap" style={{ maxHeight: 'none', boxShadow: 'none' }}>
                    <table className="data-table">
                      <thead>
                        <tr>
                          <th>Показатель</th>
                          <th>До ({recBefore.label})</th>
                          <th>После ({recAfter.label})</th>
                          <th>Разница</th>
                        </tr>
                      </thead>
                      <tbody>
                        {[
                          { name: 'Скорость загрузки', a: recBefore.downloadMbps, b: recAfter.downloadMbps, u: ' Мбит/с', low: false },
                          { name: 'Скорость отдачи', a: recBefore.uploadMbps, b: recAfter.uploadMbps, u: ' Мбит/с', low: false },
                          { name: 'Пинг в покое', a: recBefore.idlePingMs, b: recAfter.idlePingMs, u: ' мс', low: true },
                          { name: 'Сигнал Wi-Fi', a: recBefore.wifiRssiDbm, b: recAfter.wifiRssiDbm, u: ' dBm', low: false },
                          { name: 'Оценка ПК', a: recBefore.healthScore, b: recAfter.healthScore, u: '', low: false },
                        ].map((row) => {
                          const d = fmtDelta(row.a, row.b, row.u, row.low);
                          return (
                            <tr key={row.name}>
                              <td>{row.name}</td>
                              <td className="mono">{row.a != null ? `${row.a}${row.u}` : '-'}</td>
                              <td className="mono">{row.b != null ? `${row.b}${row.u}` : '-'}</td>
                              <td className="mono">
                                {d.cls ? <span className={`pill ${d.cls}`}>{d.text}</span> : d.text}
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                </div>
              )}

              <div className="table-wrap">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Время</th>
                      <th>Метка</th>
                      <th>Загрузка / Отдача</th>
                      <th>Пинг</th>
                      <th>Wi-Fi</th>
                      <th>Оценка ПК</th>
                      <th></th>
                    </tr>
                  </thead>
                  <tbody>
                    {history.map((h) => (
                      <tr key={h.id}>
                        <td className="mono">{new Date(h.timestampUtc).toLocaleString('ru-RU')}</td>
                        <td>
                          <strong>{h.label}</strong>
                          {h.tag && <span className="pill" style={{ marginLeft: 8 }}>{h.tag === 'before' ? 'До' : 'После'}</span>}
                        </td>
                        <td className="mono">
                          {h.downloadMbps != null ? `${h.downloadMbps.toFixed(1)}` : '-'} / {h.uploadMbps != null ? `${h.uploadMbps.toFixed(1)}` : '-'} Мбит/с
                        </td>
                        <td className="mono">{h.idlePingMs != null ? `${h.idlePingMs.toFixed(1)} мс` : '-'}</td>
                        <td className="mono">{h.wifiRssiDbm != null ? `${h.wifiRssiDbm} dBm` : '-'}</td>
                        <td className="mono">{h.healthScore != null ? `${h.healthScore}/100` : '-'}</td>
                        <td>
                          <button className="btn sm" onClick={() => void onDeleteHistory(h.id)}>
                            Удалить
                          </button>
                        </td>
                      </tr>
                    ))}
                    {history.length === 0 && (
                      <tr>
                        <td colSpan={7}>
                          <div className="empty-state">
                            Пока нет сохранённых замеров. Запусти тест скорости и нажми «Сохранить До / После».
                          </div>
                        </td>
                      </tr>
                    )}
                  </tbody>
                </table>
              </div>
            </>
          );
        })()}
      </div>
    </>
  );
};
