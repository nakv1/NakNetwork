import React, { useCallback, useEffect, useRef, useState } from 'react';
import { bridge } from './bridge';
import { I18nProvider } from './i18n';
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
  UpdateCheckResult,
  WifiScanPayload,
  WifiTab,
} from './types';
import {
  IconAdapter,
  IconGlobe,
  IconInfo,
  IconLan,
  IconMoon,
  IconOverview,
  IconRouter,
  IconSettings,
  IconSun,
  IconTests,
  IconWifi,
} from './components/Icons';
import { AboutModal } from './components/AboutModal';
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
  language: 'ru',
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
  const didAutoActiveWifiRef = useRef(false);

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

  const [aboutOpen, setAboutOpen] = useState(false);
  const [aboutInitialNotes, setAboutInitialNotes] = useState(false);
  const [updateInfo, setUpdateInfo] = useState<UpdateCheckResult | null>(null);
  const [checkingUpdate, setCheckingUpdate] = useState(false);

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
        return payload;
      } catch (err) {
        showToast(err instanceof Error ? err.message : 'Ошибка сканирования Wi-Fi');
        return null;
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

  const checkUpdates = useCallback(
    async (silent = false) => {
      setCheckingUpdate(true);
      try {
        const res = await bridge.invoke<UpdateCheckResult>('update.check');
        setUpdateInfo(res);
        if (!silent) {
          if (res.available) {
            showToast(`Доступна новая версия NakNetwork v${res.latestVersion}`);
          } else if (res.checked) {
            showToast('Установлена актуальная версия NakNetwork');
          } else if (res.errorMessage) {
            showToast(res.errorMessage);
          }
        }
      } catch (err) {
        if (!silent) {
          showToast(err instanceof Error ? err.message : 'Не удалось проверить обновления');
        }
      } finally {
        setCheckingUpdate(false);
      }
    },
    [showToast],
  );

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
            language: info.settings.language === 'en' ? 'en' : 'ru',
            smartHomeNoDfs: info.settings.smartHomeNoDfs ?? true,
          });
        }
        if (info.startupSection === 'about') {
          setSection('settings');
          setAboutOpen(true);
        } else if (info.startupSection) {
          const valid: NavSection[] = ['overview', 'wifi', 'dns', 'tests', 'adapter', 'lan', 'router', 'settings'];
          if (valid.includes(info.startupSection as NavSection)) {
            setSection(info.startupSection as NavSection);
          }
        }
        if (info.wasJustUpdated) {
          setAboutInitialNotes(true);
          setAboutOpen(true);
          showToast(`NakNetwork успешно обновлён до v${info.version}`);
        }

        // Тихая автопроверка обновлений в фоне через 1,5 с после запуска
        window.setTimeout(() => {
          if (mounted) void checkUpdates(true);
        }, 1500);
        const noDfs = info.settings?.smartHomeNoDfs ?? true;
        const startWifi = async () => {
          const initial = await loadWifi(false, noDfs);
          if (mounted && info.startupSection === 'wifi' && (!initial || initial.scan.networks.length <= 1)) {
            didAutoActiveWifiRef.current = true;
            await loadWifi(true, noDfs);
          }
        };
        await Promise.all([
          startWifi(),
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

  const handleApplyFix = async (fixId: string) => {
    setFixingId(fixId);
    try {
      const res = await bridge.invoke<FixExecutionResult>('fix.apply', { fixId });
      showToast(res.message);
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

  const isEn = settings.language === 'en';
  const tr = (ru: string, en: string) => (isEn ? en : ru);

  const navItems: Array<{
    id: NavSection;
    label: string;
    icon: React.ReactNode;
    badge?: number;
    badgeCrit?: boolean;
  }> = [
    { id: 'overview', label: tr('Обзор', 'Overview'), icon: <IconOverview /> },
    { id: 'wifi', label: tr('Wi-Fi эфир', 'Wi-Fi Analyzer'), icon: <IconWifi /> },
    { id: 'dns', label: tr('Сеть и DNS', 'Network & DNS'), icon: <IconGlobe /> },
    { id: 'tests', label: tr('Тесты линии', 'Line Tests'), icon: <IconTests /> },
    {
      id: 'adapter',
      label: tr('Адаптер и ПК', 'Adapter & PC'),
      icon: <IconAdapter />,
      badge: issuesCount > 0 ? issuesCount : undefined,
      badgeCrit: hasCritical,
    },
    { id: 'lan', label: tr('Домашняя сеть', 'Home Network'), icon: <IconLan /> },
    { id: 'router', label: tr('Настройка роутера', 'Router Guide'), icon: <IconRouter /> },
  ];

  return (
    <I18nProvider lang={settings.language}>
    <div className="app-shell">
      <aside className="sidebar">
        <nav className="nav-list">
          {navItems.map((item) => (
            <button
              key={item.id}
              className={`nav-item ${section === item.id ? 'active' : ''}`}
              onClick={() => {
                setSection(item.id);
                if (item.id === 'wifi' && !didAutoActiveWifiRef.current && !wifiLoading && (!wifi || wifi.scan.networks.length <= 1)) {
                  didAutoActiveWifiRef.current = true;
                  void loadWifi(true);
                }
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
          <div className="mode-toggle" title={tr('Переключатель полноты данных', 'Toggle data detail level')}>
            <button
              className={settings.mode === 'simple' ? 'active' : ''}
              onClick={() => updateSettings({ mode: 'simple' })}
            >
              {tr('Обычный', 'Simple')}
            </button>
            <button
              className={settings.mode === 'engineer' ? 'active' : ''}
              onClick={() => updateSettings({ mode: 'engineer' })}
            >
              {tr('Инженер', 'Engineer')}
            </button>
          </div>

          <div className="sidebar-tools">
            <button
              className="icon-btn"
              title={
                settings.theme === 'dark'
                  ? tr('Светлая тема', 'Light theme')
                  : tr('Тёмная тема', 'Dark theme')
              }
              onClick={() => updateSettings({ theme: settings.theme === 'dark' ? 'light' : 'dark' })}
            >
              {settings.theme === 'dark' ? <IconSun /> : <IconMoon />}
            </button>

            <button
              className="icon-btn"
              style={{ fontSize: 11.5, fontWeight: 600 }}
              title={tr('Переключить язык (RU / EN)', 'Switch language (RU / EN)')}
              onClick={() => updateSettings({ language: settings.language === 'ru' ? 'en' : 'ru' })}
            >
              {settings.language.toUpperCase()}
            </button>

            <button
              className={`icon-btn ${section === 'settings' ? 'active' : ''}`}
              title={tr('Настройки и оформление', 'Settings & appearance')}
              onClick={() => setSection('settings')}
            >
              <IconSettings size={16} />
            </button>

            <button
              className={`icon-btn ${aboutOpen ? 'active' : ''}`}
              title={
                updateInfo?.available
                  ? tr(
                      `Доступно обновление v${updateInfo.latestVersion} - О программе`,
                      `Update v${updateInfo.latestVersion} available - About`,
                    )
                  : tr('О программе и обновления', 'About & updates')
              }
              onClick={() => {
                setAboutInitialNotes(false);
                setAboutOpen(true);
              }}
            >
              <IconInfo size={16} />
              {updateInfo?.available && <span className="update-dot" />}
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
            onRefreshAll={() => {
              void loadWifi(false);
              void loadDiagnostics();
              void loadApps(false);
            }}
            onNavigate={setSection}
            onApplyFix={handleApplyFix}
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
            onNotice={showToast}
            onDnsChanged={() => void loadDiagnostics()}
          />
        )}

        {section === 'tests' && (
          <TestsView
            gatewayIp={gatewayIp}
            uiMode={settings.mode}
            history={history}
            onSaveSpeedSnapshot={handleSaveHistory}
            onDeleteHistory={handleDeleteHistory}
            onNotice={showToast}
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
            uiMode={settings.mode}
            onRefresh={() => void loadDiagnostics()}
            onRefreshEvents={() => void loadEvents()}
            onApplyFix={handleApplyFix}
            onRollback={handleRollback}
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
            scanningWifi={wifiLoading}
            onScanWifi={() => {
              didAutoActiveWifiRef.current = true;
              void loadWifi(true);
            }}
            onOpenRouter={handleOpenRouter}
          />
        )}

        {section === 'settings' && (
          <SettingsView
            appInfo={appInfo}
            settings={settings}
            onUpdateSettings={updateSettings}
            onOpenSystemTool={handleOpenSystemTool}
            onExportReport={handleExportReport}
          />
        )}
      </main>

      <AboutModal
        open={aboutOpen}
        version={appInfo?.version ?? '1.1.0'}
        updateInfo={updateInfo}
        checkingUpdate={checkingUpdate}
        initialShowNotes={aboutInitialNotes}
        onClose={() => setAboutOpen(false)}
        onCheckUpdate={() => checkUpdates(false)}
        onNotice={showToast}
      />

      {toast && (
        <div className="toast" role="status">
          <span>{toast}</span>
        </div>
      )}
    </div>
    </I18nProvider>
  );
};
