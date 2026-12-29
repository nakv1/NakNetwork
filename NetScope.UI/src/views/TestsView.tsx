import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import { useI18n } from '../i18n';
import { exportCsvFile } from '../utils/csv';
import {
  BufferbloatResult,
  DualPingSample,
  GamePingBenchmarkResult,
  LineCheckResult,
  MeasurementRecord,
  MtrResult,
  SpeedTestResult,
  UiMode,
} from '../types';
import { DualPingChart } from '../components/DualPingChart';
import { IconExport, IconRefresh } from '../components/Icons';

interface Props {
  gatewayIp?: string;
  uiMode: UiMode;
  history: MeasurementRecord[];
  onSaveSpeedSnapshot: (label: string, tag: 'before' | 'after') => Promise<void>;
  onDeleteHistory: (id: string) => Promise<void>;
  onNotice: (msg: string) => void;
}

type TestTab = 'line' | 'dual' | 'games' | 'speed' | 'mtr' | 'bufferbloat' | 'history';

export const TestsView: React.FC<Props> = ({
  gatewayIp,
  uiMode,
  history,
  onSaveSpeedSnapshot,
  onDeleteHistory,
  onNotice,
}) => {
  const { lang, tr } = useI18n();
  const [tab, setTab] = useState<TestTab>('line');
  const [beforeId, setBeforeId] = useState<string>('');
  const [afterId, setAfterId] = useState<string>('');

  // 1. Быстрая проверка линии
  const [lineRunning, setLineRunning] = useState(false);
  const [lineResult, setLineResult] = useState<LineCheckResult | null>(null);

  // 2. Двойной график «Роутер vs Интернет»
  const [dualTarget, setDualTarget] = useState('77.88.8.8');
  const [dualRunning, setDualRunning] = useState(false);
  const [dualSamples, setDualSamples] = useState<DualPingSample[]>([]);

  // 3. Игровые серверы
  const [gameRunning, setGameRunning] = useState(false);
  const [gameResult, setGameResult] = useState<GamePingBenchmarkResult | null>(null);

  // 4. Скорость (Speedtest)
  const [speedRunning, setSpeedRunning] = useState(false);
  const [speedResult, setSpeedResult] = useState<SpeedTestResult | null>(null);

  // 5. MTR
  const [mtrHost, setMtrHost] = useState('1.1.1.1');
  const [mtrRounds, setMtrRounds] = useState(5);
  const [mtrRunning, setMtrRunning] = useState(false);
  const [mtrResult, setMtrResult] = useState<MtrResult | null>(null);

  // 6. Bufferbloat
  const [bbHost, setBbHost] = useState('1.1.1.1');
  const [bbSeconds, setBbSeconds] = useState(6);
  const [bbRunning, setBbRunning] = useState(false);
  const [bbResult, setBbResult] = useState<BufferbloatResult | null>(null);

  const fmtMs = (val?: number | null) => (val != null ? `${val.toFixed(1)} ${tr('мс', 'ms')}` : '-');

  useEffect(() => {
    const offMtr = bridge.on<MtrResult>('mtr.progress', (snap) => setMtrResult(snap));
    const offDual = bridge.on<DualPingSample>('dualPing.sample', (sample) => {
      setDualSamples((prev) => [...prev.slice(-89), sample]);
    });
    return () => {
      offMtr();
      offDual();
      void bridge.invoke('network.dualPing.stop').catch(() => {});
    };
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

  const toggleDualPing = async () => {
    if (dualRunning) {
      await bridge.invoke('network.dualPing.stop').catch(() => {});
      setDualRunning(false);
      return;
    }
    setDualSamples([]);
    setDualRunning(true);
    try {
      await bridge.invoke('network.dualPing.start', {
        routerIp: gatewayIp || '',
        internetHost: dualTarget.trim() || '77.88.8.8',
        intervalMs: 350,
      });
    } catch (err) {
      setDualRunning(false);
      onNotice(err instanceof Error ? err.message : tr('Не удалось запустить мониторинг', 'Failed to start dual monitor'));
    }
  };

  const runGamePing = async () => {
    setGameRunning(true);
    try {
      const res = await bridge.invoke<GamePingBenchmarkResult>('network.gamePing', { rounds: 4 });
      setGameResult(res);
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Ошибка проверки серверов', 'Game server ping failed'));
    } finally {
      setGameRunning(false);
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

  const exportMtrCsv = async () => {
    if (!mtrResult || mtrResult.hops.length === 0) return;
    try {
      const res = await exportCsvFile(
        `naknetwork-mtr-${mtrResult.targetHost.replace(/[^a-zA-Z0-9.-]/g, '_')}.csv`,
        ['Hop', 'IP', 'Hostname', 'Loss %', 'Sent', 'Received', 'Min ms', 'Avg ms', 'Max ms', 'Jitter ms'],
        mtrResult.hops.map((h) => [
          h.hop,
          h.ipAddress,
          h.hostname,
          h.lossPercent.toFixed(1),
          h.sent,
          h.received,
          h.minMs?.toFixed(1) ?? '',
          h.avgMs?.toFixed(1) ?? '',
          h.maxMs?.toFixed(1) ?? '',
          h.jitterMs?.toFixed(1) ?? '',
        ]),
      );
      if (res.saved && res.path) {
        onNotice(tr(`MTR сохранён в CSV: ${res.path}`, `MTR exported to CSV: ${res.path}`));
      }
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Ошибка экспорта CSV', 'CSV export failed'));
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
    { id: 'pc', title: tr('1. Этот ПК и Wi-Fi', '1. This PC & Wi-Fi'), status: 'idle', metric: '-', detail: tr('Адаптер, линк и сигнал', 'Adapter, link speed, and signal') },
    { id: 'router', title: tr('2. Домашний роутер', '2. Home Router'), status: 'idle', metric: gatewayIp || '-', detail: tr('Пинг и потери до шлюза', 'Gateway ping and packet loss') },
    { id: 'dns', title: tr('3. DNS (сайты)', '3. DNS Resolution'), status: 'idle', metric: '-', detail: tr('Скорость ответа DNS', 'Real UDP DNS latency') },
    { id: 'internet', title: tr('4. Выход в интернет', '4. Internet Access'), status: 'idle', metric: '-', detail: tr('Связь с внешним сервером', 'HTTPS reachability to external nodes') },
  ];

  const visibleSteps = lineResult?.steps ?? defaultLineSteps;
  const latestDual = dualSamples.length > 0 ? dualSamples[dualSamples.length - 1] : null;

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">{tr('Тесты линии', 'Line Tests')}</h1>
          <div className="page-subtitle">
            {tr(
              'Проверка цепочки до интернета, двойной график микрофризов, пинг игровых серверов, скорость, MTR и Bufferbloat',
              'Line diagnostics, dual micro-freeze graph, game server ping, speed test, live MTR, and Bufferbloat',
            )}
          </div>
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'line' ? 'active' : ''}`} onClick={() => setTab('line')}>
          {tr('Проверка линии', 'Line Check')}
        </button>
        <button className={`subtab ${tab === 'dual' ? 'active' : ''}`} onClick={() => setTab('dual')}>
          {tr('Роутер vs Интернет', 'Router vs Internet')}
        </button>
        <button className={`subtab ${tab === 'games' ? 'active' : ''}`} onClick={() => setTab('games')}>
          {tr('Игровые серверы', 'Game Servers')}
        </button>
        <button className={`subtab ${tab === 'speed' ? 'active' : ''}`} onClick={() => setTab('speed')}>
          {tr('Скорость', 'Speedtest')}
        </button>
        <button className={`subtab ${tab === 'mtr' ? 'active' : ''}`} onClick={() => setTab('mtr')}>
          MTR
        </button>
        <button className={`subtab ${tab === 'bufferbloat' ? 'active' : ''}`} onClick={() => setTab('bufferbloat')}>
          Bufferbloat
        </button>
        <button className={`subtab ${tab === 'history' ? 'active' : ''}`} onClick={() => setTab('history')}>
          {tr(`До / После (${history.length})`, `Before / After (${history.length})`)}
        </button>
      </div>

      <div className="page-body">
        {/* ===== 1. БЫСТРАЯ ПРОВЕРКА ЛИНИИ ===== */}
        {tab === 'line' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>{tr('Быстрая проверка цепочки «ПК -> Роутер -> DNS -> Интернет»', 'Quick 4-step chain check: PC -> Router -> DNS -> Internet')}</strong>
                <div className="card-sub">
                  {tr(
                    'За 4-6 секунд показывает, на каком участке проблема - в Wi-Fi, в роутере, в DNS или у провайдера.',
                    'Pinpoints in 4-6 seconds whether an issue is on Wi-Fi, your router, DNS, or ISP.',
                  )}
                </div>
              </div>
              <button className="btn primary" disabled={lineRunning} onClick={runLineCheck}>
                <IconRefresh className={lineRunning ? 'spin' : undefined} />
                {lineRunning ? tr('Проверяю линию...', 'Checking line...') : tr('Проверить линию', 'Run Line Check')}
              </button>
            </div>

            <div className="line-chain">
              {visibleSteps.map((st) => (
                <div key={st.id} className={`line-node status-${st.status}`}>
                  <div className="line-node-head">
                    <span className="line-node-title">{st.title}</span>
                    <span className={`line-dot dot-${st.status}`} />
                  </div>
                  <div className="line-node-metric mono">{st.metric}</div>
                  <div className="line-node-detail">{st.detail}</div>
                </div>
              ))}
            </div>

            {lineResult && (
              <div className={`banner ${lineResult.overallStatus === 'ok' ? 'ok' : lineResult.overallStatus === 'fail' ? 'crit' : 'warn'}`} style={{ marginTop: 14 }}>
                <span><strong>{tr('Итог:', 'Verdict:')}</strong> {lineResult.verdict}</span>
              </div>
            )}
          </>
        )}

        {/* ===== 2. ДВОЙНОЙ ЖИВОЙ ГРАФИК «РОУТЕР VS ИНТЕРНЕТ» ===== */}
        {tab === 'dual' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div className="toolbar-group">
                <span className="card-sub">{tr('Роутер:', 'Router:')} <strong className="mono">{gatewayIp || tr('авто', 'auto')}</strong></span>
                <span className="card-sub" style={{ marginLeft: 8 }}>{tr('Внешний узел:', 'Internet target:')}</span>
                <input
                  className="text-input mono"
                  style={{ width: 170 }}
                  value={dualTarget}
                  disabled={dualRunning}
                  onChange={(e) => setDualTarget(e.target.value)}
                  placeholder="77.88.8.8 / 1.1.1.1"
                />
                {['77.88.8.8', '1.1.1.1', '8.8.8.8'].map((h) => (
                  <button
                    key={h}
                    className="btn sm"
                    disabled={dualRunning}
                    onClick={() => setDualTarget(h)}
                  >
                    {h}
                  </button>
                ))}
              </div>

              <button
                className={`btn ${dualRunning ? 'danger' : 'primary'}`}
                onClick={() => void toggleDualPing()}
              >
                {dualRunning ? tr('Остановить график', 'Stop Monitor') : tr('Запустить живой график', 'Start Live Graph')}
              </button>
            </div>

            <div className="card" style={{ marginBottom: 14 }}>
              <div className="card-header">
                <div>
                  <h3 className="card-title">{tr('Ловец микрофризов: Роутер vs Интернет', 'Micro-Freeze Catcher: Router vs Internet')}</h3>
                  <div className="card-sub">
                    {tr(
                      'Если прыгают обе линии - виноват Wi-Fi или роутер. Если роутер ровный (1-3 мс), а интернет скачет - виноват провайдер или VPN.',
                      'If both lines spike -> Wi-Fi/router issue. If router stays flat (1-3 ms) while internet spikes -> ISP or external route.',
                    )}
                  </div>
                </div>
                {dualRunning && <span className="pill accent">{tr('Идёт замер (350 мс)...', 'Live (350 ms)...')}</span>}
              </div>

              <DualPingChart samples={dualSamples} />
            </div>

            {latestDual && (
              <>
                <div className="two-col" style={{ marginBottom: 12 }}>
                  <div className="card">
                    <div className="kv-label">{tr('Роутер', 'Router')} ({latestDual.routerTarget || '-'})</div>
                    <div className="tile-value mono" style={{ color: 'var(--ok)', marginTop: 4 }}>
                      {fmtMs(latestDual.routerAvgMs)}
                    </div>
                    <div className="card-sub mono" style={{ marginTop: 4 }}>
                      {tr('Последний:', 'Last:')} {fmtMs(latestDual.routerMs)} · {tr('Джиттер:', 'Jitter:')} {fmtMs(latestDual.routerJitterMs)} · {tr('Потери:', 'Loss:')} {latestDual.routerLossPercent}%
                    </div>
                  </div>
                  <div className="card">
                    <div className="kv-label">{tr('Интернет', 'Internet')} ({latestDual.internetTarget})</div>
                    <div className="tile-value mono" style={{ color: 'var(--accent-text)', marginTop: 4 }}>
                      {fmtMs(latestDual.internetAvgMs)}
                    </div>
                    <div className="card-sub mono" style={{ marginTop: 4 }}>
                      {tr('Последний:', 'Last:')} {fmtMs(latestDual.internetMs)} · {tr('Джиттер:', 'Jitter:')} {fmtMs(latestDual.internetJitterMs)} · {tr('Потери:', 'Loss:')} {latestDual.internetLossPercent}%
                    </div>
                  </div>
                </div>

                <div className={`banner ${latestDual.verdictCode === 'ok' ? 'ok' : 'warn'}`}>
                  <span><strong>{tr('Диагноз:', 'Verdict:')}</strong> {latestDual.verdict}</span>
                </div>
              </>
            )}
          </>
        )}

        {/* ===== 3. ПРОВЕРКА ПИНГА ДО ИГРОВЫХ СЕРВЕРОВ ===== */}
        {tab === 'games' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>{tr('Проверка пинга до игровых и голосовых серверов', 'Game & Voice Server Ping Check')}</strong>
                <div className="card-sub">
                  {tr(
                    'Честный замер реального пинга, джиттера и потерь до CS2 / Dota 2, Valorant, Discord, Twitch и локальных узлов.',
                    'Honest latency, jitter, and loss check across CS2 / Dota 2, Valorant, Discord, Twitch, and edge nodes.',
                  )}
                </div>
              </div>
              <button className="btn primary" disabled={gameRunning} onClick={() => void runGamePing()}>
                <IconRefresh className={gameRunning ? 'spin' : undefined} />
                {gameRunning ? tr('Проверяю серверы...', 'Testing servers...') : tr('Проверить серверы', 'Ping Game Servers')}
              </button>
            </div>

            {gameResult?.bestServerLabel && (
              <div className="banner ok" style={{ marginBottom: 12 }}>
                <span><strong>{tr('Лучший отклик:', 'Lowest latency:')}</strong> {gameResult.bestServerLabel}</span>
              </div>
            )}

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>{tr('Игра / Сервис', 'Game / Service')}</th>
                    <th>{tr('Регион', 'Region')}</th>
                    <th>{tr('Средний пинг', 'Avg Ping')}</th>
                    <th>{tr('Мин / Макс', 'Min / Max')}</th>
                    <th>{tr('Джиттер', 'Jitter')}</th>
                    <th>{tr('Потери', 'Loss')}</th>
                    <th>{tr('Метод', 'Method')}</th>
                  </tr>
                </thead>
                <tbody>
                  {(gameResult?.servers ?? []).map((srv) => {
                    const pingColor =
                      srv.avgMs == null
                        ? 'var(--crit)'
                        : srv.avgMs <= 45
                          ? 'var(--ok)'
                          : srv.avgMs <= 90
                            ? 'var(--warn)'
                            : 'var(--crit)';
                    return (
                      <tr key={srv.id}>
                        <td style={{ fontWeight: 600 }}>{srv.game}</td>
                        <td>{srv.region}</td>
                        <td className="mono" style={{ fontWeight: 600, color: pingColor }}>
                          {srv.avgMs != null ? `${srv.avgMs.toFixed(1)} ${tr('мс', 'ms')}` : tr('Нет ответа', 'Timeout')}
                        </td>
                        <td className="mono">
                          {srv.minMs != null && srv.maxMs != null ? `${srv.minMs} / ${srv.maxMs}` : '-'}
                        </td>
                        <td className="mono">{fmtMs(srv.jitterMs)}</td>
                        <td className="mono" style={{ color: srv.lossPercent > 0 ? 'var(--crit)' : 'var(--muted)' }}>
                          {srv.lossPercent}%
                        </td>
                        <td className="mono" style={{ fontSize: 12, color: 'var(--muted)' }}>{srv.method}</td>
                      </tr>
                    );
                  })}
                  {(!gameResult || gameResult.servers.length === 0) && (
                    <tr>
                      <td colSpan={7}>
                        <div className="empty-state">
                          {gameRunning
                            ? tr('Опрашиваю серверы CS2, Valorant, Discord, Twitch...', 'Probing CS2, Valorant, Discord, Twitch servers...')
                            : tr('Нажми «Проверить серверы», чтобы замерить реальный пинг и потери по регионам.', 'Click "Ping Game Servers" to test real latency and packet loss by region.')}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </>
        )}

        {/* ===== 4. ВСТРОЕННЫЙ SPEEDTEST ===== */}
        {tab === 'speed' && (
          <>
            <div className="banner" style={{ marginBottom: 14 }}>
              <div>
                <strong>{tr('Встроенный замер скорости (Приём / Отдача / Пинг)', 'Built-in Speed Test (Download / Upload / Ping)')}</strong>
                <div className="card-sub">
                  {tr(
                    'Честный замер по нескольким потокам (~10 сек) с автообходом перехвата ICMP в VPN и запасными серверами.',
                    'Multi-stream ~10s test with VPN ICMP bypass and automatic fallback servers.',
                  )}
                </div>
              </div>
              <div className="toolbar-group">
                {speedResult && !speedResult.errorMessage && (
                  <>
                    <button className="btn sm" onClick={() => void onSaveSpeedSnapshot(tr('Скорость До', 'Speed Before'), 'before')}>
                      {tr('Сохранить «До»', 'Save "Before"')}
                    </button>
                    <button className="btn sm" onClick={() => void onSaveSpeedSnapshot(tr('Скорость После', 'Speed After'), 'after')}>
                      {tr('Сохранить «После»', 'Save "After"')}
                    </button>
                  </>
                )}
                <button className="btn primary" disabled={speedRunning} onClick={runSpeedTest}>
                  <IconRefresh className={speedRunning ? 'spin' : undefined} />
                  {speedRunning ? tr('Замеряю скорость...', 'Measuring...') : tr('Замерить скорость', 'Run Speedtest')}
                </button>
              </div>
            </div>

            {speedResult?.errorMessage && (
              <div className="banner crit">
                <span>{speedResult.errorMessage}</span>
              </div>
            )}

            <div className="tiles-grid" style={{ gridTemplateColumns: 'repeat(3, minmax(0, 1fr))' }}>
              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">
                  <span>{tr('Загрузка (Download)', 'Download')}</span>
                  <span className="mono">{tr('Мбит/с', 'Mbps')}</span>
                </div>
                <div className="tile-value mono" style={{ fontSize: 28, color: 'var(--ok)' }}>
                  {speedResult?.downloadMbps != null ? speedResult.downloadMbps.toFixed(1) : speedRunning ? '...' : '-'}
                </div>
                <div className="tile-meta">
                  {speedResult ? `${tr('Сервер:', 'Server:')} ${speedResult.serverLabel}` : tr('Скорость приёма данных', 'Incoming throughput')}
                </div>
              </div>

              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">
                  <span>{tr('Отдача (Upload)', 'Upload')}</span>
                  <span className="mono">{tr('Мбит/с', 'Mbps')}</span>
                </div>
                <div className="tile-value mono" style={{ fontSize: 28, color: 'var(--accent-text)' }}>
                  {speedResult?.uploadMbps != null ? speedResult.uploadMbps.toFixed(1) : speedRunning ? '...' : '-'}
                </div>
                <div className="tile-meta">{tr('Скорость отправки данных', 'Outgoing throughput')}</div>
              </div>

              <div className="tile" style={{ cursor: 'default' }}>
                <div className="tile-label">
                  <span>{tr('Пинг / Джиттер', 'Ping / Jitter')}</span>
                  <span className="mono">{speedResult?.probeMethod || 'ICMP'}</span>
                </div>
                <div className="tile-value mono" style={{ fontSize: 26 }}>
                  {speedResult?.pingMs != null ? `${speedResult.pingMs.toFixed(1)} ${tr('мс', 'ms')}` : speedRunning ? '...' : '-'}
                </div>
                <div className="tile-meta mono">
                  {speedResult?.jitterMs != null ? `${tr('Джиттер:', 'Jitter:')} ${speedResult.jitterMs.toFixed(1)} ${tr('мс', 'ms')}` : tr('Стабильность задержки', 'Latency stability')}
                </div>
              </div>
            </div>

            {speedResult && !speedResult.errorMessage && (
              <div className="banner ok">
                <span>{speedResult.verdict}</span>
              </div>
            )}
          </>
        )}

        {/* ===== 5. ЖИВОЙ MTR ===== */}
        {tab === 'mtr' && (
          <>
            <div className="table-toolbar">
              <div className="toolbar-group">
                <input
                  className="text-input mono"
                  style={{ width: 220 }}
                  value={mtrHost}
                  onChange={(e) => setMtrHost(e.target.value)}
                  placeholder="1.1.1.1, ya.ru, 192.168.0.1"
                />
                <select
                  className="text-input"
                  value={mtrRounds}
                  onChange={(e) => setMtrRounds(Number(e.target.value))}
                >
                  <option value={5}>{tr('5 раундов', '5 rounds')}</option>
                  <option value={10}>{tr('10 раундов', '10 rounds')}</option>
                  <option value={20}>{tr('20 раундов', '20 rounds')}</option>
                </select>
                {!mtrRunning ? (
                  <button className="btn primary" onClick={runMtr}>
                    {tr('Запустить MTR', 'Start MTR')}
                  </button>
                ) : (
                  <button className="btn danger" onClick={stopMtr}>
                    {tr('Остановить', 'Stop')}
                  </button>
                )}
                {uiMode === 'engineer' && mtrResult && mtrResult.hops.length > 0 && (
                  <button className="btn" onClick={() => void exportMtrCsv()}>
                    <IconExport />
                    CSV
                  </button>
                )}
              </div>

              <div className="toolbar-group">
                <span style={{ fontSize: 12, color: 'var(--muted)' }}>{tr('Быстро:', 'Quick:')}</span>
                {['1.1.1.1', '77.88.8.8', 'ya.ru'].map((h) => (
                  <button key={h} className="btn sm" onClick={() => setMtrHost(h)}>
                    {h}
                  </button>
                ))}
                {gatewayIp && (
                  <button className="btn sm" onClick={() => setMtrHost(gatewayIp)}>
                    {tr('Роутер', 'Router')} ({gatewayIp})
                  </button>
                )}
              </div>
            </div>

            {mtrResult?.errorMessage && (
              <div className="banner crit">
                <span>{mtrResult.errorMessage}</span>
              </div>
            )}

            {mtrResult && mtrResult.verdict && (
              <div className="banner" style={{ marginBottom: 12 }}>
                <span>{mtrResult.verdict}</span>
                <span className="mono" style={{ color: 'var(--muted)' }}>
                  {tr('Раунд', 'Round')} {mtrResult.roundsCompleted}/{mtrResult.totalRounds}
                </span>
              </div>
            )}

            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>{tr('Узел (IP / Хост)', 'Hop (IP / Host)')}</th>
                    <th>{tr('Потери', 'Loss')}</th>
                    <th>{tr('Отпр/Пол', 'Sent/Recv')}</th>
                    <th>{tr('Послед.', 'Last')}</th>
                    <th>{tr('Средний', 'Avg')}</th>
                    <th>{tr('Мин / Макс', 'Min / Max')}</th>
                    <th>{tr('Джиттер', 'Jitter')}</th>
                  </tr>
                </thead>
                <tbody>
                  {(mtrResult?.hops ?? []).map((h) => (
                    <tr key={h.hop} className={h.isDestination ? 'row-connected' : ''}>
                      <td className="mono">{h.hop}</td>
                      <td>
                        <div className="mono">{h.ipAddress || '*'}</div>
                        {h.hostname && <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{h.hostname}</div>}
                      </td>
                      <td className="mono" style={{ color: h.lossPercent > 0 ? 'var(--warn)' : 'var(--muted)' }}>
                        {h.lossPercent.toFixed(0)}%
                      </td>
                      <td className="mono">{h.sent}/{h.received}</td>
                      <td className="mono">{fmtMs(h.lastMs)}</td>
                      <td className="mono" style={{ fontWeight: 600 }}>{fmtMs(h.avgMs)}</td>
                      <td className="mono">{h.minMs != null ? `${h.minMs.toFixed(1)} / ${h.maxMs?.toFixed(1)}` : '-'}</td>
                      <td className="mono">{fmtMs(h.jitterMs)}</td>
                    </tr>
                  ))}
                  {(!mtrResult || mtrResult.hops.length === 0) && (
                    <tr>
                      <td colSpan={8}>
                        <div className="empty-state">
                          {mtrRunning
                            ? tr('Определение маршрута и сбор раундов...', 'Tracing route and collecting rounds...')
                            : tr('Выбери адрес (например 1.1.1.1 или свой роутер) и нажми «Запустить MTR».', 'Pick a host (e.g. 1.1.1.1 or your router) and click "Start MTR".')}
                        </div>
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </>
        )}

        {/* ===== 6. BUFFERBLOAT ===== */}
        {tab === 'bufferbloat' && (
          <>
            <div className="table-toolbar">
              <div className="toolbar-group">
                <input
                  className="text-input mono"
                  style={{ width: 200 }}
                  value={bbHost}
                  onChange={(e) => setBbHost(e.target.value)}
                  placeholder="1.1.1.1"
                />
                <select
                  className="text-input"
                  value={bbSeconds}
                  onChange={(e) => setBbSeconds(Number(e.target.value))}
                >
                  <option value={5}>{tr('5 сек нагрузки', '5s load')}</option>
                  <option value={6}>{tr('6 сек нагрузки', '6s load')}</option>
                  <option value={10}>{tr('10 сек нагрузки', '10s load')}</option>
                </select>
                <button className="btn primary" disabled={bbRunning} onClick={runBufferbloat}>
                  <IconRefresh className={bbRunning ? 'spin' : undefined} />
                  {bbRunning ? tr('Идёт замер под нагрузкой...', 'Measuring under load...') : tr('Запустить Bufferbloat', 'Run Bufferbloat Test')}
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
                        {tr('Метод:', 'Method:')} {bbResult.probeMethod} · {tr('Нагрузка', 'Load')} ~{bbResult.estimatedDownloadMbps ?? '-'} {tr('Мбит/с', 'Mbps')}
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
                    <h3 className="card-title" style={{ marginBottom: 8 }}>{tr('В покое', 'Idle')}</h3>
                    <div className="detail-grid" style={{ marginTop: 0 }}>
                      <div>
                        <div className="kv-label">{tr('Средний пинг', 'Avg Ping')}</div>
                        <div className="kv-val mono" style={{ fontSize: 17 }}>{fmtMs(bbResult.idlePingAvgMs)}</div>
                      </div>
                      <div>
                        <div className="kv-label">{tr('Мин / Макс', 'Min / Max')}</div>
                        <div className="kv-val mono">{fmtMs(bbResult.idlePingMinMs)} / {fmtMs(bbResult.idlePingMaxMs)}</div>
                      </div>
                      <div>
                        <div className="kv-label">{tr('Джиттер', 'Jitter')}</div>
                        <div className="kv-val mono">{fmtMs(bbResult.idleJitterMs)}</div>
                      </div>
                    </div>
                  </div>

                  <div className="card">
                    <h3 className="card-title" style={{ marginBottom: 8 }}>{tr('Под нагрузкой', 'Under Load')}</h3>
                    <div className="detail-grid" style={{ marginTop: 0 }}>
                      <div>
                        <div className="kv-label">{tr('Средний пинг', 'Avg Ping')}</div>
                        <div className="kv-val mono" style={{ fontSize: 17 }}>{fmtMs(bbResult.loadedPingAvgMs)}</div>
                      </div>
                      <div>
                        <div className="kv-label">{tr('Прирост / Пик', 'Increase / Peak')}</div>
                        <div className="kv-val mono" style={{ color: 'var(--warn)' }}>
                          +{fmtMs(bbResult.latencyIncreaseMs)} (+{fmtMs(bbResult.peakIncreaseMs)})
                        </div>
                      </div>
                      <div>
                        <div className="kv-label">{tr('Джиттер', 'Jitter')}</div>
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
                    {tr(
                      'Проверяет, насколько растёт пинг при скачивании файлов. Помогает понять, нужен ли QoS / SQM на роутере.',
                      'Measures how much latency spikes while downloading. Helps decide if your router needs QoS / SQM.',
                    )}
                  </div>
                </div>
              )
            )}
          </>
        )}

        {/* ===== 7. СРАВНЕНИЕ ЗАМЕРОВ «ДО / ПОСЛЕ» ===== */}
        {tab === 'history' && (() => {
          const recBefore = history.find((h) => h.id === beforeId) ?? history[history.length - 1] ?? null;
          const recAfter = history.find((h) => h.id === afterId) ?? history[0] ?? null;
          const canCompare = Boolean(recBefore && recAfter && recBefore.id !== recAfter.id);
          const locale = lang === 'en' ? 'en-US' : 'ru-RU';

          const fmtDelta = (a?: number | null, b?: number | null, unit = '', lowerBetter = false) => {
            if (a == null || b == null) return { text: '-', cls: '' };
            const diff = b - a;
            if (Math.abs(diff) < 0.05) return { text: tr('без изменений', 'no change'), cls: '' };
            const better = lowerBetter ? diff < 0 : diff > 0;
            const sign = diff > 0 ? '+' : '';
            return { text: `${sign}${diff.toFixed(1)}${unit}`, cls: better ? 'ok' : 'crit' };
          };

          return (
            <>
              <div className="banner" style={{ marginBottom: 14 }}>
                <div>
                  <strong>{tr('Сравнение «До / После»', 'Before / After Comparison')}</strong>
                  <div className="card-sub">
                    {tr(
                      'Сохраняй замеры до и после смены канала, DNS или настроек адаптера, чтобы видеть честную разницу.',
                      'Save snapshots before and after changing channels, DNS, or adapter settings to verify real gains.',
                    )}
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 8 }}>
                  <button className="btn" onClick={() => void onSaveSpeedSnapshot(tr('Замер До', 'Before Snapshot'), 'before')}>
                    {tr('Сохранить «До»', 'Save "Before"')}
                  </button>
                  <button className="btn primary" onClick={() => void onSaveSpeedSnapshot(tr('Замер После', 'After Snapshot'), 'after')}>
                    {tr('Сохранить «После»', 'Save "After"')}
                  </button>
                </div>
              </div>

              {canCompare && recBefore && recAfter && (
                <div className="card" style={{ marginBottom: 14 }}>
                  <div className="card-header">
                    <h3 className="card-title">{tr('Сравнение двух снимков', 'Compare Two Snapshots')}</h3>
                    <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                      <select className="text-input" value={recBefore.id} onChange={(e) => setBeforeId(e.target.value)}>
                        {history.map((h) => (
                          <option key={h.id} value={h.id}>
                            {tr('До:', 'Before:')} {h.label} ({new Date(h.timestampUtc).toLocaleTimeString(locale)})
                          </option>
                        ))}
                      </select>
                      <select className="text-input" value={recAfter.id} onChange={(e) => setAfterId(e.target.value)}>
                        {history.map((h) => (
                          <option key={h.id} value={h.id}>
                            {tr('После:', 'After:')} {h.label} ({new Date(h.timestampUtc).toLocaleTimeString(locale)})
                          </option>
                        ))}
                      </select>
                    </div>
                  </div>

                  <div className="table-wrap" style={{ maxHeight: 'none', boxShadow: 'none' }}>
                    <table className="data-table">
                      <thead>
                        <tr>
                          <th>{tr('Показатель', 'Metric')}</th>
                          <th>{tr('До', 'Before')} ({recBefore.label})</th>
                          <th>{tr('После', 'After')} ({recAfter.label})</th>
                          <th>{tr('Разница', 'Delta')}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {[
                          { name: tr('Скорость загрузки', 'Download Speed'), a: recBefore.downloadMbps, b: recAfter.downloadMbps, u: ` ${tr('Мбит/с', 'Mbps')}`, low: false },
                          { name: tr('Скорость отдачи', 'Upload Speed'), a: recBefore.uploadMbps, b: recAfter.uploadMbps, u: ` ${tr('Мбит/с', 'Mbps')}`, low: false },
                          { name: tr('Пинг в покое', 'Idle Ping'), a: recBefore.idlePingMs, b: recAfter.idlePingMs, u: ` ${tr('мс', 'ms')}`, low: true },
                          { name: tr('Сигнал Wi-Fi', 'Wi-Fi Signal'), a: recBefore.wifiRssiDbm, b: recAfter.wifiRssiDbm, u: ' dBm', low: false },
                          { name: tr('Оценка ПК', 'PC Health Score'), a: recBefore.healthScore, b: recAfter.healthScore, u: '', low: false },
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
                      <th>{tr('Время', 'Time')}</th>
                      <th>{tr('Метка', 'Label')}</th>
                      <th>{tr('Загрузка / Отдача', 'Down / Up')}</th>
                      <th>{tr('Пинг', 'Ping')}</th>
                      <th>Wi-Fi</th>
                      <th>{tr('Оценка ПК', 'PC Score')}</th>
                      <th></th>
                    </tr>
                  </thead>
                  <tbody>
                    {history.map((h) => (
                      <tr key={h.id}>
                        <td className="mono">{new Date(h.timestampUtc).toLocaleString(locale)}</td>
                        <td>
                          <strong>{h.label}</strong>
                          {h.tag && (
                            <span className="pill" style={{ marginLeft: 8 }}>
                              {h.tag === 'before' ? tr('До', 'Before') : tr('После', 'After')}
                            </span>
                          )}
                        </td>
                        <td className="mono">
                          {h.downloadMbps != null ? `${h.downloadMbps.toFixed(1)}` : '-'} / {h.uploadMbps != null ? `${h.uploadMbps.toFixed(1)}` : '-'} {tr('Мбит/с', 'Mbps')}
                        </td>
                        <td className="mono">{h.idlePingMs != null ? `${h.idlePingMs.toFixed(1)} ${tr('мс', 'ms')}` : '-'}</td>
                        <td className="mono">{h.wifiRssiDbm != null ? `${h.wifiRssiDbm} dBm` : '-'}</td>
                        <td className="mono">{h.healthScore != null ? `${h.healthScore}/100` : '-'}</td>
                        <td>
                          <button className="btn sm" onClick={() => void onDeleteHistory(h.id)}>
                            {tr('Удалить', 'Delete')}
                          </button>
                        </td>
                      </tr>
                    ))}
                    {history.length === 0 && (
                      <tr>
                        <td colSpan={7}>
                          <div className="empty-state">
                            {tr(
                              'Пока нет сохранённых замеров. Запусти тест скорости и нажми «Сохранить До / После».',
                              'No snapshots yet. Run a speed test and click "Save Before / After".',
                            )}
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
