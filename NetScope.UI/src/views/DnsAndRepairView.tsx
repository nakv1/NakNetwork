import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import { formatPresetName, useI18n } from '../i18n';
import {
  AdapterDnsState,
  DnsApplyResult,
  DnsBenchmarkResult,
  NetworkRepairResult,
} from '../types';
import { IconRefresh } from '../components/Icons';

interface Props {
  onNotice: (msg: string) => void;
  onDnsChanged?: () => void;
}

export const DnsAndRepairView: React.FC<Props> = ({ onNotice, onDnsChanged }) => {
  const { lang, tr } = useI18n();
  const [tab, setTab] = useState<'dns' | 'repair'>('dns');

  const [adapters, setAdapters] = useState<AdapterDnsState[]>([]);
  const [loadingAdapters, setLoadingAdapters] = useState(false);
  const [targetScope, setTargetScope] = useState<string>('active-non-vpn');
  const [applyingId, setApplyingId] = useState<string | null>(null);

  const [benchRunning, setBenchRunning] = useState(false);
  const [benchResult, setBenchResult] = useState<DnsBenchmarkResult | null>(null);

  const [customOpen, setCustomOpen] = useState(false);
  const [customPrimary, setCustomPrimary] = useState('');
  const [customSecondary, setCustomSecondary] = useState('');

  const [repairBusy, setRepairBusy] = useState<string | null>(null);
  const [lastRepair, setLastRepair] = useState<NetworkRepairResult | null>(null);

  const dnsCards = [
    {
      id: 'cloudflare',
      name: 'Cloudflare',
      ip: '1.1.1.1 / 1.0.0.1',
      primaryIp: '1.1.1.1',
      desc: tr('Быстрый и приватный DNS без логирования запросов', 'Fast, privacy-first DNS with zero query logging'),
      tags: [tr('Быстрый', 'Fast'), tr('Приватность', 'Privacy'), tr('Для игр', 'Gaming')],
      badge: tr('Рекомендуемый', 'Recommended'),
    },
    {
      id: 'google',
      name: 'Google',
      ip: '8.8.8.8 / 8.8.4.4',
      primaryIp: '8.8.8.8',
      desc: tr('Надёжный и широко поддерживаемый DNS-сервис', 'Reliable, globally distributed DNS service'),
      tags: [tr('Надёжный', 'Reliable'), tr('Быстрый', 'Fast'), tr('Для игр', 'Gaming')],
    },
    {
      id: 'yandex',
      name: tr('Яндекс.DNS', 'Yandex DNS'),
      ip: '77.88.8.8 / 77.88.8.1',
      primaryIp: '77.88.8.8',
      desc: tr('Российские серверы с минимальным пингом по РФ', 'Low-latency servers for Russia & Eastern Europe'),
      tags: [tr('Серверы в РФ', 'RU Servers'), tr('Быстрый', 'Fast'), tr('Надёжный', 'Reliable')],
    },
    {
      id: 'opendns',
      name: 'OpenDNS',
      ip: '208.67.222.222 / 208.67.220.220',
      primaryIp: '208.67.222.222',
      desc: tr('DNS от Cisco со встроенной защитой от фишинга', 'Cisco DNS with built-in phishing protection'),
      tags: [tr('Фильтрация', 'Filtering'), tr('Надёжный', 'Reliable'), 'Cisco'],
    },
    {
      id: 'quad9',
      name: 'Quad9',
      ip: '9.9.9.9 / 149.112.112.112',
      primaryIp: '9.9.9.9',
      desc: tr('Фокус на безопасности с блокировкой вредоносных доменов', 'Security-focused DNS blocking malicious domains'),
      tags: [tr('Защита', 'Security'), tr('От угроз', 'Malware block'), tr('Приватность', 'Privacy')],
    },
    {
      id: 'adguard',
      name: 'AdGuard DNS',
      ip: '94.140.14.14 / 94.140.15.15',
      primaryIp: '94.140.14.14',
      desc: tr('Блокирует рекламу, трекеры и опасные сайты', 'Blocks ads, trackers, and malicious domains'),
      tags: [tr('Без рекламы', 'Ad-block'), tr('От угроз', 'Threats'), tr('Приватность', 'Privacy')],
    },
  ];

  const repairActions = [
    {
      id: 'flush-dns',
      title: tr('Сбросить кэш DNS Windows', 'Flush Windows DNS Cache'),
      desc: tr('Очищает устаревшие адреса сайтов (ipconfig /flushdns). Безопасно, без разрыва сети.', 'Clears stale DNS records (ipconfig /flushdns). Safe, no disconnect.'),
    },
    {
      id: 'renew-ip',
      title: tr('Обновить IP-адрес (DHCP)', 'Renew IP Address (DHCP)'),
      desc: tr('Заново запрашивает IP у роутера (release + renew) на активном адаптере.', 'Requests a fresh IP lease from your router on the active adapter.'),
    },
    {
      id: 'flush-arp',
      title: tr('Очистить кэш ARP', 'Clear ARP Cache'),
      desc: tr('Сбрасывает устаревшие связи IP-MAC в локальной сети (netsh delete arpcache).', 'Resets stale local IP-to-MAC entries (netsh delete arpcache).'),
    },
    {
      id: 'reset-winsock',
      title: tr('Сбросить Winsock', 'Reset Winsock Catalog'),
      desc: tr('Восстанавливает сетевой стек Windows после сбоев VPN или драйверов (потребуется перезагрузка).', 'Repairs Windows sockets after broken VPNs or drivers (reboot recommended).'),
    },
  ];

  const refreshAdapters = async () => {
    setLoadingAdapters(true);
    try {
      const list = await bridge.invoke<AdapterDnsState[]>('dns.getAdapters');
      setAdapters(list);
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Не удалось прочитать DNS адаптеров', 'Failed to read adapter DNS'));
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
      onNotice(err instanceof Error ? err.message : tr('Ошибка проверки DNS', 'DNS benchmark failed'));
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
      if (res.success) onDnsChanged?.();
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Ошибка применения DNS', 'Failed to apply DNS'));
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
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Ошибка выполнения команды', 'Repair command failed'));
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
          <h1 className="page-title">{tr('Сеть и DNS', 'Network & DNS')}</h1>
          <div className="page-subtitle">
            {tr(
              'Быстрое переключение DNS в 1 клик, поиск самого быстрого сервера и починка сети Windows',
              '1-click DNS switching, real UDP DNS benchmark, and Windows network stack repair',
            )}
          </div>
        </div>
        <div className="page-actions">
          <button className="btn" disabled={loadingAdapters} onClick={() => void refreshAdapters()} title={tr('Обновить', 'Refresh')}>
            <IconRefresh className={loadingAdapters ? 'spin' : undefined} />
          </button>
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${tab === 'dns' ? 'active' : ''}`} onClick={() => setTab('dns')}>
          DNS
        </button>
        <button className={`subtab ${tab === 'repair' ? 'active' : ''}`} onClick={() => setTab('repair')}>
          {tr('Починка сети', 'Network Repair')}
        </button>
      </div>

      <div className="page-body">
        {tab === 'dns' && (
          <>
            <div className="card" style={{ marginBottom: 12 }}>
              <div className="card-header" style={{ marginBottom: 10 }}>
                <h2 className="card-title">{tr('Текущие настройки DNS', 'Current DNS Settings')}</h2>
                <div className="toolbar-group">
                  <span className="card-sub">{tr('Применять к:', 'Apply to:')}</span>
                  <select
                    className="text-input"
                    style={{ height: 32, fontSize: 13 }}
                    value={targetScope}
                    onChange={(e) => setTargetScope(e.target.value)}
                  >
                    <option value="active-non-vpn">{tr('Все активные (без VPN)', 'All active (excluding VPN)')}</option>
                    {adapters
                      .filter((a) => !a.isVpn)
                      .map((a) => (
                        <option key={a.adapterName} value={a.adapterName}>
                          {tr(`Только ${a.adapterName}`, `Only ${a.adapterName}`)}
                        </option>
                      ))}
                    <option value="all-active">{tr('Все активные (включая VPN)', 'All active (including VPN)')}</option>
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
                      <span className="pill info">{tr('Авто (DHCP)', 'Auto (DHCP)')}</span>
                    ) : (
                      <span className="pill accent">{formatPresetName(a.activePresetName, lang)}</span>
                    )}
                  </div>
                ))}
                {adapters.length === 0 && (
                  <div className="card-sub">{tr('Активных сетевых адаптеров не найдено.', 'No active network adapters found.')}</div>
                )}
              </div>
            </div>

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
                <h2 className="card-title">{tr('Найти самый быстрый DNS', 'Find Fastest DNS')}</h2>
                <div className="card-sub" style={{ marginTop: 3 }}>
                  {benchResult
                    ? benchResult.recommendation
                    : tr(
                        'Замеряет реальное время DNS-ответа для всех серверов и подсвечивает самый быстрый.',
                        'Measures real UDP DNS response times across all servers and highlights the fastest.',
                      )}
                </div>
              </div>
              <button className="btn primary" disabled={benchRunning} onClick={() => void runBenchmark()}>
                <IconRefresh className={benchRunning ? 'spin' : undefined} />
                {benchRunning ? tr('Проверяю DNS...', 'Testing DNS...') : tr('Проверить все DNS', 'Test All DNS')}
              </button>
            </div>

            <div className="dns-grid">
              {dnsCards.map((card) => {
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
                            {ping.avgMs?.toFixed(1)} {tr('мс', 'ms')}
                          </span>
                        ) : (
                          <span className="pill crit">{ping.status}</span>
                        )
                      ) : isSelected ? (
                        <span className="pill accent">{tr('Активен', 'Active')}</span>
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
                  <strong style={{ fontSize: 15 }}>{tr('Автоматически (DHCP)', 'Automatic (DHCP)')}</strong>
                  {activePreset === 'dhcp' && <span className="pill accent">{tr('Активен', 'Active')}</span>}
                </div>
                <div className="card-sub" style={{ marginTop: 2 }}>
                  {tr('Использовать стандартные DNS от роутера или провайдера', 'Use default DNS servers provided by your router or ISP')}
                </div>
              </div>
              {applyingId === 'dhcp' && <span className="card-sub">{tr('Применяю...', 'Applying...')}</span>}
            </div>

            <div className="card">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
                <strong style={{ fontSize: 15 }}>{tr('Свой DNS', 'Custom DNS')}</strong>
                <button className="btn sm" onClick={() => setCustomOpen((o) => !o)}>
                  {customOpen ? tr('Скрыть', 'Hide') : tr('Показать', 'Show')}
                </button>
              </div>
              {customOpen && (
                <div className="toolbar-group" style={{ marginTop: 14 }}>
                  <input
                    className="text-input mono"
                    style={{ width: 210 }}
                    value={customPrimary}
                    onChange={(e) => setCustomPrimary(e.target.value)}
                    placeholder={tr('Основной (напр. 1.1.1.1)', 'Primary (e.g. 1.1.1.1)')}
                  />
                  <input
                    className="text-input mono"
                    style={{ width: 210 }}
                    value={customSecondary}
                    onChange={(e) => setCustomSecondary(e.target.value)}
                    placeholder={tr('Запасной (необязательно)', 'Secondary (optional)')}
                  />
                  <button
                    className="btn primary"
                    disabled={applyingId !== null || !customPrimary.trim()}
                    onClick={() => void applyDns('custom')}
                  >
                    {applyingId === 'custom' ? tr('Применяю...', 'Applying...') : tr('Применить', 'Apply')}
                  </button>
                </div>
              )}
            </div>
          </>
        )}

        {tab === 'repair' && (
          <>
            <div className="two-col" style={{ marginBottom: 14 }}>
              {repairActions.map((item) => (
                <div key={item.id} className="card">
                  <div className="card-header" style={{ marginBottom: 8 }}>
                    <h3 className="card-title">{item.title}</h3>
                    <button
                      className="btn sm primary"
                      disabled={repairBusy !== null}
                      onClick={() => void runRepair(item.id)}
                    >
                      {repairBusy === item.id ? tr('Выполняю...', 'Running...') : tr('Выполнить', 'Run')}
                    </button>
                  </div>
                  <div style={{ fontSize: 13.5, color: 'var(--text-sub)' }}>{item.desc}</div>
                </div>
              ))}
            </div>

            {lastRepair && (
              <div className="card">
                <div className="card-header" style={{ marginBottom: 8 }}>
                  <h3 className="card-title">{lastRepair.message}</h3>
                  {lastRepair.rebootRecommended && (
                    <span className="pill warn">{tr('Рекомендуется перезагрузка', 'Reboot recommended')}</span>
                  )}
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
                      color: 'var(--text-sub)',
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
