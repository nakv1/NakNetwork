import React, { useCallback, useEffect, useState } from 'react';
import { bridge } from './bridge';
import {
  AppInfo,
  AppSettings,
  FixExecutionResult,
  FixSnapshot,
  LanScanResult,
  MeasurementRecord,
  NavSection,
  NetworkAppsSnapshot,
  NetworkEventsReport,
  SystemDiagnosticsReport,
  WifiScanPayload,
  WifiTab,
} from './types';
import {
  IconAdapter,
  IconGlobe,
  IconLan,
  IconMoon,
  IconOverview,
  IconRouter,
  IconSettings,
  IconShield,
  IconSun,
  IconTests,
  IconWifi,
} from './components/Icons';
import { OverviewView } from './views/OverviewView';
import { WifiView } from './views/WifiView';
import { DnsAndRepairView } from './views/DnsAndRepairView';
import { TestsView } from './views/TestsView';
import { AdapterView } from './views/AdapterView';
import { LanView } from './views/LanView';
import { RouterGuideView } from './views/RouterGuideView';
import { SettingsView } from './views/SettingsView';

const DEFAULT_SETTINGS: AppSettings = {
  theme: 'dark',
  palette: 'champagne',
  mode: 'simple',
  smartHomeNoDfs: true,
};

export const App: React.FC = () => {
  const [section, setSection] = useState<NavSection>('overview');
  const [wifiTab, setWifiTab] = useState<WifiTab>('table');
  const [autoRefreshSec, setAutoRefreshSec] = useState<number>(0);

  const [appInfo, setAppInfo] = useState<AppInfo | null>(null);
  const [settings, setSettings] = useState<AppSettings>(DEFAULT_SETTINGS);

  const [wifi, setWifi] = useState<WifiScanPayload | null>(null);
  const [wifiLoading, setWifiLoading] = useState(false);

  const [diagnostics, setDiagnostics] = useState<SystemDiagnosticsReport | null>(null);
  const [diagLoading, setDiagLoading] = useState(false);

  const [eventsReport, setEventsReport] = useState<NetworkEventsReport | null>(null);
  const [eventsLoading, setEventsLoading] = useState(false);

  const [snapshots, setSnapshots] = useState<FixSnapshot[]>([]);
  const [history, setHistory] = useState<MeasurementRecord[]>([]);
  const [fixingId, setFixingId] = useState<string | null>(null);

  const [lan, setLan] = useState<LanScanResult | null>(null);
  const [lanLoading, setLanLoading] = useState(false);

  const [apps, setApps] = useState<NetworkAppsSnapshot | null>(null);
  const [appsLoading, setAppsLoading] = useState(false);

  const [toast, setToast] = useState<string | null>(null);

  const showToast = useCallback((message: string) => {
    setToast(message);
    window.setTimeout(() => {
      setToast((curr) => (curr === message ? null : curr));
    }, 4400);
  }, []);

  useEffect(() => {
    document.documentElement.setAttribute('data-theme', settings.theme);
    document.documentElement.setAttribute('data-palette', settings.palette);
  }, [settings.theme, settings.palette]);

  const updateSettings = useCallback(
    async (patch: Partial<AppSettings>) => {
      const next: AppSettings = { ...settings, ...patch };
      setSettings(next);
      try {
        await bridge.invoke('app.saveSettings', next as unknown as Record<string, unknown>);
      } catch {
        // ignore
      }
    },
    [settings],
  );

  const loadWifi = useCallback(
    async (activeScan: boolean, smartHomeOverride?: boolean) => {
      setWifiLoading(true);
      try {
        const allowDfs = !(smartHomeOverride ?? settings.smartHomeNoDfs);
        const payload = await bridge.invoke<WifiScanPayload>('wifi.scan', {
          activeScan,
          allowDfs,
        });
        setWifi(payload);
      } catch (err) {
        showToast(err instanceof Error ? err.message : 'Ошибка сканирования Wi-Fi');
      } finally {
        setWifiLoading(false);
      }
    },
    [settings.smartHomeNoDfs, showToast],
  );

  useEffect(() => {
    if (section !== 'wifi' || autoRefreshSec <= 0) return;
    const id = window.setInterval(() => {
      if (!document.hidden) {
        void loadWifi(false);
      }
    }, autoRefreshSec * 1000);
    return () => window.clearInterval(id);
  }, [section, autoRefreshSec, loadWifi]);

  const loadDiagnostics = useCallback(async () => {
    setDiagLoading(true);
    try {
      const [diag, snaps, hist] = await Promise.all([
        bridge.invoke<SystemDiagnosticsReport>('diagnostics.run'),
        bridge.invoke<FixSnapshot[]>('fix.listSnapshots'),
        bridge.invoke<MeasurementRecord[]>('history.list'),
      ]);
      setDiagnostics(diag);
      setSnapshots(snaps);
      setHistory(hist);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка системной диагностики');
    } finally {
      setDiagLoading(false);
    }
  }, [showToast]);

  const loadEvents = useCallback(async () => {
    setEventsLoading(true);
    try {
      const rep = await bridge.invoke<NetworkEventsReport>('diagnostics.events');
      setEventsReport(rep);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка чтения журнала событий');
    } finally {
      setEventsLoading(false);
    }
  }, [showToast]);

  const loadApps = useCallback(
    async (includeListeningOnly = false) => {
      setAppsLoading(true);
      try {
        const snap = await bridge.invoke<NetworkAppsSnapshot>('network.apps', {
          trafficSampleMs: 500,
          includeListeningOnly,
        });
        setApps(snap);
      } catch (err) {
        showToast(err instanceof Error ? err.message : 'Ошибка чтения сетевых программ');
      } finally {
        setAppsLoading(false);
      }
    },
    [showToast],
  );

  const loadLan = useCallback(async () => {
    setLanLoading(true);
    try {
      const res = await bridge.invoke<LanScanResult>('network.lan', {
        skipActiveProbe: false,
        resolveHostnames: true,
      });
      setLan(res);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка сканирования LAN');
    } finally {
      setLanLoading(false);
    }
  }, [showToast]);

  useEffect(() => {
    let mounted = true;
    (async () => {
      try {
        const info = await bridge.invoke<AppInfo>('app.getInfo');
        if (!mounted) return;
        setAppInfo(info);
        if (info.settings) {
          setSettings({
            theme: info.settings.theme || 'dark',
            palette: info.settings.palette || 'champagne',
            mode: info.settings.mode || 'simple',
            smartHomeNoDfs: info.settings.smartHomeNoDfs ?? true,
          });
        }
        if (info.startupSection) {
          const valid: NavSection[] = ['overview', 'wifi', 'dns', 'tests', 'adapter', 'lan', 'router', 'settings'];
          if (valid.includes(info.startupSection as NavSection)) {
            setSection(info.startupSection as NavSection);
          }
        }
        await Promise.all([
          loadWifi(false, info.settings?.smartHomeNoDfs ?? true),
          loadDiagnostics(),
          loadApps(false),
        ]);
      } catch (err) {
        if (mounted) {
          showToast(err instanceof Error ? err.message : 'Нет связи с NakNetwork');
        }
      }
    })();
    return () => {
      mounted = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const handleRestartAdmin = async (targetSection: NavSection = section, pendingFixId?: string) => {
    try {
      const res = await bridge.invoke<{ started: boolean; message: string }>('app.restartAsAdmin', {
        section: targetSection,
        pendingFixId,
      });
      if (!res.started) showToast(res.message);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Не удалось запросить UAC');
    }
  };

  const handleApplyFix = async (fixId: string) => {
    setFixingId(fixId);
    try {
      const res = await bridge.invoke<FixExecutionResult>('fix.apply', { fixId });
      showToast(res.message);
      if (res.requiresAdmin) {
        await handleRestartAdmin('adapter', fixId);
        return;
      }
      if (res.success) {
        await loadDiagnostics();
      }
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка применения исправления');
    } finally {
      setFixingId(null);
    }
  };

  const handleRollback = async (snapshotId: string) => {
    setFixingId(snapshotId);
    try {
      const res = await bridge.invoke<FixExecutionResult>('fix.rollback', { snapshotId });
      showToast(res.message);
      if (res.requiresAdmin) {
        await handleRestartAdmin('adapter');
        return;
      }
      if (res.success) {
        await loadDiagnostics();
      }
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка отката');
    } finally {
      setFixingId(null);
    }
  };

  const handleExportReport = async () => {
    showToast('Подготовка сетевого отчёта...');
    try {
      const res = await bridge.invoke<{ saved: boolean; canceled?: boolean; path?: string }>('report.export', {
        activeWifi: false,
      });
      if (res.saved && res.path) {
        showToast(`Отчёт сохранён: ${res.path}`);
      } else if (!res.canceled) {
        showToast('Не удалось сохранить отчёт.');
      }
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка экспорта');
    }
  };

  const handleSaveHistory = async (label: string, tag: 'before' | 'after') => {
    try {
      await bridge.invoke<MeasurementRecord>('history.save', {
        label,
        tag,
        captureCurrent: true,
      });
      const updated = await bridge.invoke<MeasurementRecord[]>('history.list');
      setHistory(updated);
      showToast(`Снимок «${label}» сохранён в историю.`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Ошибка сохранения снимка');
    }
  };

  const handleDeleteHistory = async (id: string) => {
    await bridge.invoke('history.delete', { id });
    const updated = await bridge.invoke<MeasurementRecord[]>('history.list');
    setHistory(updated);
  };

  const handleOpenSystemTool = async (target: 'location' | 'ncpa') => {
    try {
      await bridge.invoke('app.openSystemTool', { target });
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Не удалось открыть инструмент Windows');
    }
  };

  const handleOpenRouter = async (ipAddress: string) => {
    try {
      const res = await bridge.invoke<{ opened: boolean; message: string }>('app.openRouterAdmin', {
        ipAddress,
      });
      showToast(res.message);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Не удалось открыть страницу роутера');
    }
  };

  const issuesCount =
    diagnostics?.checks.filter((c) => c.severity === 'Critical' || c.severity === 'Warning').length ?? 0;
  const hasCritical = diagnostics?.checks.some((c) => c.severity === 'Critical') ?? false;
  const gatewayIp =
    lan?.gatewayIp ||
    diagnostics?.defaultRoutes.find((r) => !r.isVpnOrTunnel && r.nextHop && r.nextHop !== '0.0.0.0')?.nextHop;
  const connectedNetwork = wifi?.scan.networks.find((n) => n.isConnected) ?? null;

  const navItems: Array<{
    id: NavSection;
    label: string;
    icon: React.ReactNode;
    badge?: number;
    badgeCrit?: boolean;
  }> = [
    { id: 'overview', label: 'Обзор', icon: <IconOverview /> },
    { id: 'wifi', label: 'Wi-Fi эфир', icon: <IconWifi /> },
    { id: 'dns', label: 'Сеть и DNS', icon: <IconGlobe /> },
    { id: 'tests', label: 'Тесты линии', icon: <IconTests /> },
    {
      id: 'adapter',
      label: 'Адаптер и ПК',
      icon: <IconAdapter />,
      badge: issuesCount > 0 ? issuesCount : undefined,
      badgeCrit: hasCritical,
    },
    { id: 'lan', label: 'Домашняя сеть', icon: <IconLan /> },
    { id: 'router', label: 'Настройка роутера', icon: <IconRouter /> },
  ];

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <nav className="nav-list">
          {navItems.map((item) => (
            <button
              key={item.id}
              className={`nav-item ${section === item.id ? 'active' : ''}`}
              onClick={() => {
                setSection(item.id);
                if (item.id === 'lan' && !lan && !lanLoading) {
                  void loadLan();
                }
                if (item.id === 'adapter' && !eventsReport && !eventsLoading) {
                  void loadEvents();
                }
              }}
            >
              <span className="nav-icon">{item.icon}</span>
              <span>{item.label}</span>
              {item.badge != null && (
                <span className={`nav-badge ${item.badgeCrit ? 'crit' : ''}`}>{item.badge}</span>
              )}
            </button>
          ))}
        </nav>

        <div className="sidebar-footer">
          <div className="mode-toggle" title="Переключатель полноты данных">
            <button
              className={settings.mode === 'simple' ? 'active' : ''}
              onClick={() => updateSettings({ mode: 'simple' })}
            >
              Обычный
            </button>
            <button
              className={settings.mode === 'engineer' ? 'active' : ''}
              onClick={() => updateSettings({ mode: 'engineer' })}
            >
              Инженер
            </button>
          </div>

          <div className="sidebar-tools">
            <button
              className="icon-btn"
              title={settings.theme === 'dark' ? 'Светлая тема' : 'Тёмная тема'}
              onClick={() => updateSettings({ theme: settings.theme === 'dark' ? 'light' : 'dark' })}
            >
              {settings.theme === 'dark' ? <IconSun /> : <IconMoon />}
            </button>

            <button
              className={`icon-btn ${section === 'settings' ? 'active' : ''}`}
              title="Настройки и оформление"
              onClick={() => setSection('settings')}
            >
              <IconSettings size={16} />
            </button>

            <button
              className={`admin-pill ${appInfo?.isAdministrator ? 'is-admin' : ''}`}
              onClick={() => {
                if (!appInfo?.isAdministrator) void handleRestartAdmin(section);
              }}
              title={
                appInfo?.isAdministrator
                  ? 'Запущено с правами администратора'
                  : 'Перезапустить от имени администратора (UAC)'
              }
            >
              <IconShield size={13} />
              {appInfo?.isAdministrator ? 'Админ' : 'UAC'}
            </button>
          </div>
        </div>
      </aside>

      <main className="main-area">
        {section === 'overview' && (
          <OverviewView
            wifi={wifi}
            diagnostics={diagnostics}
            apps={apps}
            loading={wifiLoading || diagLoading}
            fixingId={fixingId}
            isAdmin={Boolean(appInfo?.isAdministrator)}
            onRefreshAll={() => {
              void loadWifi(false);
              void loadDiagnostics();
              void loadApps(false);
            }}
            onNavigate={setSection}
            onApplyFix={handleApplyFix}
            onRestartAdmin={handleRestartAdmin}
            onExportReport={handleExportReport}
            onQuickSaveHistory={(tag) =>
              void handleSaveHistory(tag === 'before' ? 'Снимок До' : 'Снимок После', tag)
            }
            onCopySummary={(text) => {
              void navigator.clipboard.writeText(text).then(
                () => showToast('Краткий отчёт скопирован в буфер обмена'),
                () => showToast('Не удалось скопировать в буфер обмена')
              );
            }}
          />
        )}

        {section === 'wifi' && (
          <WifiView
            data={wifi}
            loading={wifiLoading}
            uiMode={settings.mode}
            smartHomeNoDfs={settings.smartHomeNoDfs}
            activeTab={wifiTab}
            autoRefreshSec={autoRefreshSec}
            onAutoRefreshChange={setAutoRefreshSec}
            onTabChange={setWifiTab}
            onScan={(active) => void loadWifi(active)}
            onToggleSmartHome={(val) => {
              void updateSettings({ smartHomeNoDfs: val });
              void loadWifi(false, val);
            }}
            onOpenLocationSettings={() => void handleOpenSystemTool('location')}
            onOpenRouterGuide={() => setSection('router')}
            onCopyNotice={showToast}
          />
        )}

        {section === 'dns' && (
          <DnsAndRepairView
            isAdmin={Boolean(appInfo?.isAdministrator)}
            onNotice={showToast}
            onRestartAdmin={() => void handleRestartAdmin('dns')}
          />
        )}

        {section === 'tests' && (
          <TestsView
            gatewayIp={gatewayIp}
            history={history}
            onSaveSpeedSnapshot={handleSaveHistory}
            onDeleteHistory={handleDeleteHistory}
          />
        )}

        {section === 'adapter' && (
          <AdapterView
            diagnostics={diagnostics}
            eventsReport={eventsReport}
            eventsLoading={eventsLoading}
            snapshots={snapshots}
            history={history}
            loading={diagLoading}
            fixingId={fixingId}
            isAdmin={Boolean(appInfo?.isAdministrator)}
            uiMode={settings.mode}
            onRefresh={() => void loadDiagnostics()}
            onRefreshEvents={() => void loadEvents()}
            onApplyFix={handleApplyFix}
            onRollback={handleRollback}
            onRestartAdmin={(fixId) => void handleRestartAdmin('adapter', fixId)}
            onOpenSystemTool={handleOpenSystemTool}
            onSaveHistory={handleSaveHistory}
            onDeleteHistory={handleDeleteHistory}
          />
        )}

        {section === 'lan' && (
          <LanView
            lan={lan}
            apps={apps}
            lanLoading={lanLoading}
            appsLoading={appsLoading}
            onScanLan={() => void loadLan()}
            onRefreshApps={(inc) => void loadApps(inc)}
            onOpenRouter={handleOpenRouter}
          />
        )}

        {section === 'router' && (
          <RouterGuideView
            connectedNetwork={connectedNetwork}
            advice={wifi?.advice}
            gatewayIp={gatewayIp}
            onOpenRouter={handleOpenRouter}
          />
        )}

        {section === 'settings' && (
          <SettingsView
            appInfo={appInfo}
            settings={settings}
            onUpdateSettings={updateSettings}
            onRestartAdmin={() => void handleRestartAdmin('settings')}
            onOpenSystemTool={handleOpenSystemTool}
            onExportReport={handleExportReport}
          />
        )}
      </main>

      {toast && (
        <div className="toast" role="status">
          <span>{toast}</span>
        </div>
      )}
    </div>
  );
};
