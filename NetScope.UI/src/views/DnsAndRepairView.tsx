import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import {
  AdapterDnsState,
  DnsApplyResult,
  DnsBenchmarkResult,
  NetworkRepairResult,
} from '../types';
import { IconRefresh } from '../components/Icons';

interface Props {
  isAdmin: boolean;
  onNotice: (msg: string) => void;
  onRestartAdmin: () => void;
}

const DNS_CARDS = [
  {
    id: 'cloudflare',
    name: 'Cloudflare',
    ip: '1.1.1.1 / 1.0.0.1',
    primaryIp: '1.1.1.1',
    desc: 'Быстрый и приватный DNS без логирования запросов',
    tags: ['Быстрый', 'Приватность', 'Для игр'],
    badge: 'Рекомендуемый',
  },
  {
    id: 'google',
    name: 'Google',
    ip: '8.8.8.8 / 8.8.4.4',
    primaryIp: '8.8.8.8',
    desc: 'Надёжный и широко поддерживаемый DNS-сервис',
    tags: ['Надёжный', 'Быстрый', 'Для игр'],
  },
  {
    id: 'yandex',
    name: 'Яндекс.DNS',
    ip: '77.88.8.8 / 77.88.8.1',
    primaryIp: '77.88.8.8',
    desc: 'Российские серверы с минимальным пингом по РФ',
    tags: ['Серверы в РФ', 'Быстрый', 'Надёжный'],
  },
  {
    id: 'opendns',
    name: 'OpenDNS',
    ip: '208.67.222.222 / 208.67.220.220',
    primaryIp: '208.67.222.222',
    desc: 'DNS от Cisco со встроенной защитой от фишинга',
    tags: ['Фильтрация', 'Надёжный', 'Cisco'],
  },
  {
    id: 'quad9',
    name: 'Quad9',
    ip: '9.9.9.9 / 149.112.112.112',
    primaryIp: '9.9.9.9',
    desc: 'Фокус на безопасности с блокировкой вредоносных доменов',
    tags: ['Защита', 'От угроз', 'Приватность'],
  },
  {
    id: 'adguard',
    name: 'AdGuard DNS',
    ip: '94.140.14.14 / 94.140.15.15',
    primaryIp: '94.140.14.14',
    desc: 'Блокирует рекламу, трекеры и опасные сайты',
    tags: ['Без рекламы', 'От угроз', 'Приватность'],
  },
];

const REPAIR_ACTIONS = [
  {
    id: 'flush-dns',
    title: 'Сбросить кэш DNS Windows',
    desc: 'Очищает устаревшие адреса сайтов (ipconfig /flushdns). Безопасно, без разрыва сети.',
    needsAdmin: false,
  },
  {
    id: 'renew-ip',
    title: 'Обновить IP-адрес (DHCP)',
    desc: 'Заново запрашивает IP у роутера (release + renew). Помогает после перезагрузки роутера.',
    needsAdmin: false,
  },
  {
    id: 'flush-arp',
    title: 'Очистить кэш ARP',
    desc: 'Сбрасывает таблицу MAC-адресов локальной сети. Помогает при замене роутера или репитера.',
    needsAdmin: true,
  },
  {
    id: 'reset-winsock',
    title: 'Сбросить каталог Winsock',
    desc: 'Восстанавливает сетевые сокеты Windows после сбоя VPN или фильтров. Потребуется перезагрузка.',
    needsAdmin: true,
  },
];

export const DnsAndRepairView: React.FC<Props> = ({ isAdmin, onNotice, onRestartAdmin }) => {
  const [tab, setTab] = useState<'dns' | 'repair'>('dns');
  const [adapters, setAdapters] = useState<AdapterDnsState[]>([]);
  const [targetScope, setTargetScope] = useState<string>('active-non-vpn');
  const [loadingAdapters, setLoadingAdapters] = useState(false);
  const [applyingId, setApplyingId] = useState<string | null>(null);

  const [benchRunning, setBenchRunning] = useState(false);
  const [benchResult, setBenchResult] = useState<DnsBenchmarkResult | null>(null);

  const [customOpen, setCustomOpen] = useState(false);
  const [customPrimary, setCustomPrimary] = useState('');
  const [customSecondary, setCustomSecondary] = useState('');

  const [repairBusy, setRepairBusy] = useState<string | null>(null);
  const [lastRepair, setLastRepair] = useState<NetworkRepairResult | null>(null);

  const refreshAdapters = async () => {
    setLoadingAdapters(true);
    try {
      const list = await bridge.invoke<AdapterDnsState[]>('dns.getAdapters');
      setAdapters(list);
    } catch (err) {
      onNotice(err instanceof Error ? err.message : 'Ошибка чтения DNS адаптеров');
    } finally {
      setLoadingAdapters(false);
    }
  };

  useEffect(() => {
    void refreshAdapters();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const runBenchmark = async () => {
    setBenchRunning(true);
    try {
      const res = await bridge.invoke<DnsBenchmarkResult>('network.dns', {
        testDomain: 'example.com',
        rounds: 3,
      });
      setBenchResult(res);
    } catch (err) {
      onNotice(err instanceof Error ? err.message : 'Ошибка DNS-бенчмарка');
    } finally {
      setBenchRunning(false);
    }
  };

  const applyDns = async (presetId: string) => {
    setApplyingId(presetId);
    try {
      const res = await bridge.invoke<DnsApplyResult>('dns.apply', {
        presetId,
        targetScope,
        customPrimary: presetId === 'custom' ? customPrimary.trim() : undefined,
        customSecondary: presetId === 'custom' ? customSecondary.trim() : undefined,
      });
      setAdapters(res.currentStates);
      onNotice(res.message);
      if (res.requiresAdmin) {
        onRestartAdmin();
      }
    } catch (err) {
      onNotice(err instanceof Error ? err.message : 'Ошибка применения DNS');
    } finally {
      setApplyingId(null);
    }
  };

  const runRepair = async (action: string) => {
    setRepairBusy(action);
    try {
      const res = await bridge.invoke<NetworkRepairResult>('network.repair', { action });
      setLastRepair(res);
      onNotice(res.message);
      if (res.requiresAdmin) onRestartAdmin();
    } catch (err) {
      onNotice(err instanceof Error ? err.message : 'Ошибка выполнения команды');
    } finally {
      setRepairBusy(null);
    }
  };

  const primaryNonVpn = adapters.find((a) => !a.isVpn) ?? adapters[0];
  const activePreset = primaryNonVpn?.activePresetId ?? 'dhcp';

  const getPingForIp = (ip: string) => {
    if (!benchResult) return null;
    return benchResult.results.find((r) => r.ipAddress === ip) ?? null;
  };

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">Сеть и DNS</h1>
          <div className="page-subtitle">
            Быстрое переключение DNS в 1 клик, поиск самого быстрого сервера и починка сети Windows
          </div>
        </div>
        <div className="page-actions">
          <button className="btn" disabled={loadingAdapters} onClick={() => void refreshAdapters()} title="Обновить">
            <IconRefresh className={loadingAdapters ? 'spin' : undefined} />
          </button>
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'dns' ? 'active' : ''}`} onClick={() => setTab('dns')}>
          DNS
        </button>
        <button className={`subtab ${tab === 'repair' ? 'active' : ''}`} onClick={() => setTab('repair')}>
          Починка сети
        </button>
      </div>

      <div className="page-body">
        {tab === 'dns' && (
          <>
            {/* Текущие настройки DNS */}
            <div className="card" style={{ marginBottom: 12 }}>
              <div className="card-header" style={{ marginBottom: 10 }}>
                <h2 className="card-title">Текущие настройки DNS</h2>
                <div className="toolbar-group">
                  <span className="card-sub">Применять к:</span>
                  <select
                    className="text-input"
                    style={{ height: 32, fontSize: 13 }}
                    value={targetScope}
                    onChange={(e) => setTargetScope(e.target.value)}
                  >
                    <option value="active-non-vpn">Все активные (без VPN)</option>
                    {adapters
                      .filter((a) => !a.isVpn)
                      .map((a) => (
                        <option key={a.adapterName} value={a.adapterName}>
                          Только {a.adapterName}
                        </option>
                      ))}
                    <option value="all-active">Все активные (включая VPN)</option>
                  </select>
                </div>
              </div>

              <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                {adapters.map((a) => (
                  <div
                    key={a.adapterName}
                    style={{
                      display: 'flex',
                      justifyContent: 'space-between',
                      alignItems: 'center',
                      gap: 10,
                      fontSize: 13.5,
                    }}
                  >
                    <div>
                      <span style={{ color: 'var(--ok)', marginRight: 8 }}>✓</span>
                      <strong>{a.adapterName}</strong>
                      <span className="mono" style={{ color: 'var(--muted)', marginLeft: 10, fontSize: 12.5 }}>
                        {a.dnsServers.length > 0 ? a.dnsServers.join(', ') : 'DHCP'}
                      </span>
                    </div>
                    {a.isVpn ? (
                      <span className="pill">VPN</span>
                    ) : a.activePresetId === 'dhcp' ? (
                      <span className="pill info">Авто (DHCP)</span>
                    ) : (
                      <span className="pill accent">{a.activePresetName}</span>
                    )}
                  </div>
                ))}
                {adapters.length === 0 && (
                  <div className="card-sub">Активных сетевых адаптеров не найдено.</div>
                )}
              </div>
            </div>

            {/* Найти самый быстрый DNS */}
            <div
              className="card"
              style={{
                marginBottom: 14,
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 14,
                flexWrap: 'wrap',
              }}
            >
              <div>
                <h2 className="card-title">Найти самый быстрый DNS</h2>
                <div className="card-sub" style={{ marginTop: 3 }}>
                  {benchResult
                    ? benchResult.recommendation
                    : 'Замеряет реальное время DNS-ответа для всех серверов и подсвечивает самый быстрый.'}
                </div>
              </div>
              <button className="btn primary" disabled={benchRunning} onClick={() => void runBenchmark()}>
                <IconRefresh className={benchRunning ? 'spin' : undefined} />
                {benchRunning ? 'Проверяю DNS...' : 'Проверить все DNS'}
              </button>
            </div>

            {/* 6 карточек DNS 3x2 */}
            <div className="dns-grid">
              {DNS_CARDS.map((card) => {
                const isSelected = activePreset === card.id;
                const ping = getPingForIp(card.primaryIp);
                const isFastest =
                  benchResult?.fastestServerIp && benchResult.fastestServerIp === card.primaryIp;

                return (
                  <button
                    key={card.id}
                    className={`dns-card ${isSelected ? 'selected' : ''}`}
                    disabled={applyingId !== null}
                    onClick={() => void applyDns(card.id)}
                  >
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                      <strong style={{ fontSize: 15 }}>{card.name}</strong>
                      {ping ? (
                        ping.queriesSucceeded > 0 ? (
                          <span className={`pill mono ${isFastest ? 'accent' : 'ok'}`}>
                            {ping.avgMs?.toFixed(1)} мс
                          </span>
                        ) : (
                          <span className="pill crit">{ping.status}</span>
                        )
                      ) : isSelected ? (
                        <span className="pill accent">Активен</span>
                      ) : card.badge ? (
                        <span className="pill info">{card.badge}</span>
                      ) : null}
                    </div>
                    <div className="dns-ip">{card.ip}</div>
                    <div className="dns-desc">{card.desc}</div>
                    <div className="dns-tags">
                      {card.tags.map((t) => (
                        <span key={t} className="dns-tag">
                          {t}
                        </span>
                      ))}
                    </div>
                  </button>
                );
              })}
            </div>

            {/* Полоса Автоматически (DHCP) */}
            <div
              className={`card ${activePreset === 'dhcp' ? 'active-gold' : ''}`}
              style={{
                marginBottom: 12,
                cursor: 'pointer',
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 12,
              }}
              onClick={() => {
                if (applyingId === null) void applyDns('dhcp');
              }}
            >
              <div>
                <div style={{ display: 'flex', alignItems: 'center', gap: 9 }}>
                  <strong style={{ fontSize: 15 }}>Автоматически (DHCP)</strong>
                  {activePreset === 'dhcp' && <span className="pill accent">Активен</span>}
                </div>
                <div className="card-sub" style={{ marginTop: 2 }}>
                  Использовать стандартные DNS от роутера или провайдера
                </div>
              </div>
              {applyingId === 'dhcp' && <span className="card-sub">Применяю...</span>}
            </div>

            {/* Свой DNS */}
            <div className="card">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <strong style={{ fontSize: 15 }}>Свой DNS</strong>
                <button className="btn sm" onClick={() => setCustomOpen((o) => !o)}>
                  {customOpen ? 'Скрыть' : 'Показать'}
                </button>
              </div>
              {customOpen && (
                <div className="toolbar-group" style={{ marginTop: 14 }}>
                  <input
                    className="text-input mono"
                    style={{ width: 210 }}
                    value={customPrimary}
                    onChange={(e) => setCustomPrimary(e.target.value)}
                    placeholder="Основной (напр. 1.1.1.1)"
                  />
                  <input
                    className="text-input mono"
                    style={{ width: 210 }}
                    value={customSecondary}
                    onChange={(e) => setCustomSecondary(e.target.value)}
                    placeholder="Запасной (необязательно)"
                  />
                  <button
                    className="btn primary"
                    disabled={applyingId !== null || !customPrimary.trim()}
                    onClick={() => void applyDns('custom')}
                  >
                    {applyingId === 'custom' ? 'Применяю...' : 'Применить'}
                  </button>
                </div>
              )}
            </div>
          </>
        )}

        {tab === 'repair' && (
          <>
            <div className="two-col" style={{ marginBottom: 14 }}>
              {REPAIR_ACTIONS.map((item) => (
                <div key={item.id} className="card">
                  <div className="card-header" style={{ marginBottom: 8 }}>
                    <h3 className="card-title">{item.title}</h3>
                    <button
                      className="btn sm primary"
                      disabled={repairBusy !== null}
                      onClick={() => void runRepair(item.id)}
                    >
                      {repairBusy === item.id ? 'Выполняю...' : 'Выполнить'}
                    </button>
                  </div>
                  <div style={{ fontSize: 13.5, color: 'var(--text-sub)' }}>{item.desc}</div>
                  {item.needsAdmin && !isAdmin && (
                    <div style={{ fontSize: 12, color: 'var(--warn)', marginTop: 6 }}>
                      Требуются права администратора
                    </div>
                  )}
                </div>
              ))}
            </div>

            {lastRepair && (
              <div className="card">
                <div className="card-header" style={{ marginBottom: 8 }}>
                  <h3 className="card-title">{lastRepair.message}</h3>
                  {lastRepair.rebootRecommended && <span className="pill warn">Рекомендуется перезагрузка</span>}
                </div>
                {lastRepair.output && (
                  <pre
                    className="mono"
                    style={{
                      margin: 0,
                      padding: 12,
                      borderRadius: 9,
                      background: 'var(--field)',
                      border: '1px solid var(--border)',
                      fontSize: 12,
                      whiteSpace: 'pre-wrap',
                      maxHeight: 220,
                      overflow: 'auto',
                    }}
                  >
                    {lastRepair.output}
                  </pre>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </>
  );
};
