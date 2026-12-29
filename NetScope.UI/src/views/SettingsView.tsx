import React from 'react';
import { useI18n } from '../i18n';
import { AppInfo, AppSettings, LanguageCode, PaletteName, ThemeMode, UiMode } from '../types';
import { IconExport } from '../components/Icons';

interface Props {
  appInfo: AppInfo | null;
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onOpenSystemTool: (target: 'location' | 'ncpa') => void;
  onExportReport: () => void;
}

export const SettingsView: React.FC<Props> = ({
  appInfo,
  settings,
  onUpdateSettings,
  onOpenSystemTool,
  onExportReport,
}) => {
  const { tr } = useI18n();

  const palettes: Array<{
    id: PaletteName;
    name: string;
    desc: string;
    swatches: string[];
  }> = [
    {
      id: 'champagne',
      name: tr('Шампань (Фирменная)', 'Champagne (Signature)'),
      desc: tr(
        'Тёмная чёрно-золотая в стиле NakClean и чистая светлая тема в стиле Apple.',
        'Signature dark obsidian-gold and clean Apple-style light theme.',
      ),
      swatches: ['#0a0a0c', '#ddb44b', '#f5f5f7', '#0071e3'],
    },
    {
      id: 'emerald',
      name: tr('Графит и Изумруд', 'Graphite & Emerald'),
      desc: tr(
        'Спокойный технический графит со сдержанным изумрудным акцентом.',
        'Calm technical graphite paired with a subtle emerald accent.',
      ),
      swatches: ['#0b0e11', '#1b222a', '#2ebd85', '#f4f6f8'],
    },
    {
      id: 'mono',
      name: tr('Монохром (Минимал)', 'Monochrome (Minimal)'),
      desc: tr(
        'Строгий нейтральный чёрно-белый стиль без цветовых акцентов.',
        'Strict neutral black-and-white look with no color distractions.',
      ),
      swatches: ['#0b0b0d', '#1d1d22', '#e4e4e7', '#f6f6f8'],
    },
  ];

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">{tr('Настройки и оформление', 'Settings & Appearance')}</h1>
        </div>
      </div>

      <div className="page-body">
        <div className="card" style={{ marginBottom: 14 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">{tr('Вариант оформления', 'Appearance & Theme')}</h2>
              <div className="card-sub">
                {tr('Выбери цветовую схему интерфейса - сохраняется автоматически', 'Choose your color palette and theme - saved automatically')}
              </div>
            </div>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              <div className="seg-tabs">
                <button
                  className={`seg-tab ${settings.language === 'ru' ? 'active' : ''}`}
                  onClick={() => onUpdateSettings({ language: 'ru' as LanguageCode })}
                >
                  Русский
                </button>
                <button
                  className={`seg-tab ${settings.language === 'en' ? 'active' : ''}`}
                  onClick={() => onUpdateSettings({ language: 'en' as LanguageCode })}
                >
                  English
                </button>
              </div>
              <div className="seg-tabs">
                <button
                  className={`seg-tab ${settings.theme === 'dark' ? 'active' : ''}`}
                  onClick={() => onUpdateSettings({ theme: 'dark' as ThemeMode })}
                >
                  {tr('Тёмная тема', 'Dark')}
                </button>
                <button
                  className={`seg-tab ${settings.theme === 'light' ? 'active' : ''}`}
                  onClick={() => onUpdateSettings({ theme: 'light' as ThemeMode })}
                >
                  {tr('Светлая тема', 'Light')}
                </button>
              </div>
            </div>
          </div>

          <div className="palette-grid">
            {palettes.map((p) => {
              const active = settings.palette === p.id;
              return (
                <button
                  key={p.id}
                  className={`palette-card ${active ? 'active' : ''}`}
                  onClick={() => onUpdateSettings({ palette: p.id })}
                >
                  <div className="swatch-row">
                    {p.swatches.map((hex) => (
                      <span key={hex} className="swatch" style={{ background: hex }} />
                    ))}
                  </div>
                  <div style={{ fontWeight: 600, fontSize: 13.5, marginBottom: 4 }}>{p.name}</div>
                  <div style={{ fontSize: 12, color: 'var(--text-sub)' }}>{p.desc}</div>
                </button>
              );
            })}
          </div>
        </div>

        <div className="two-col" style={{ marginBottom: 14 }}>
          <div className="card">
            <h3 className="card-title" style={{ marginBottom: 6 }}>
              {tr('Режим интерфейса', 'Interface Mode')}
            </h3>
            <div className="card-sub" style={{ marginBottom: 12 }}>
              {tr(
                'В «Обычном» режиме показаны главные столбцы и простые советы. В «Инженере» открываются все колонки таблицы Wi-Fi, экспорт CSV и технические данные.',
                'Simple mode shows essential columns and plain advice. Engineer mode unlocks all Wi-Fi table columns, CSV export, and technical diagnostics.',
              )}
            </div>
            <div className="seg-tabs">
              <button
                className={`seg-tab ${settings.mode === 'simple' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ mode: 'simple' as UiMode })}
              >
                {tr('Обычный', 'Simple')}
              </button>
              <button
                className={`seg-tab ${settings.mode === 'engineer' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ mode: 'engineer' as UiMode })}
              >
                {tr('Инженер (все данные)', 'Engineer (full data)')}
              </button>
            </div>
          </div>

          <div className="card">
            <h3 className="card-title" style={{ marginBottom: 6 }}>
              {tr('Советник каналов Wi-Fi', 'Wi-Fi Channel Advisor')}
            </h3>
            <div className="card-sub" style={{ marginBottom: 12 }}>
              {tr(
                'Режим совместимости «Умный дом / ТВ» исключает DFS-каналы (52 - 144) на 5 ГГц, чтобы телевизоры и колонки не отваливались.',
                'Smart Home / TV compatibility mode avoids 5 GHz DFS channels (52 - 144) so TVs and smart devices never drop out.',
              )}
            </div>
            <label className="switch">
              <input
                type="checkbox"
                checked={settings.smartHomeNoDfs}
                onChange={(e) => onUpdateSettings({ smartHomeNoDfs: e.target.checked })}
              />
              {tr('Исключать DFS-каналы по умолчанию', 'Avoid DFS channels by default')}
            </label>
          </div>
        </div>

        <div className="card">
          <div className="card-header">
            <div>
              <h3 className="card-title">{tr('Система, права и отчёт', 'System, Privileges & Report')}</h3>
              <div className="card-sub">
                NakNetwork v{appInfo?.version ?? '1.1.0'} · {tr('ПК', 'PC')} {appInfo?.machineName ?? '-'}
              </div>
            </div>
            <div className="toolbar-group">
              <button className="btn" onClick={onExportReport}>
                <IconExport />
                {tr('Экспорт отчёта JSON', 'Export JSON Report')}
              </button>
            </div>
          </div>

          <div className="detail-grid">
            <div>
              <div className="kv-label">{tr('Права процесса', 'Process Privileges')}</div>
              <div className="kv-val">
                {appInfo?.isAdministrator
                  ? tr('Администратор (исправления доступны)', 'Administrator (fixes enabled)')
                  : tr('Обычный пользователь', 'Standard user')}
              </div>
            </div>
            <div>
              <div className="kv-label">{tr('Журнал откатов', 'Rollback Journal')}</div>
              <div className="kv-val mono" style={{ fontSize: 11.5, wordBreak: 'break-all' }}>
                {appInfo?.rollbackJournalPath ?? '-'}
              </div>
            </div>
            <div>
              <div className="kv-label">{tr('История «До / После»', 'Before / After History')}</div>
              <div className="kv-val mono" style={{ fontSize: 11.5, wordBreak: 'break-all' }}>
                {appInfo?.historyPath ?? '-'}
              </div>
            </div>
          </div>

          <div className="toolbar-group" style={{ marginTop: 14 }}>
            <button className="btn sm" onClick={() => onOpenSystemTool('location')}>
              {tr('Разрешение «Местоположение» Windows', 'Windows Location Privacy')}
            </button>
            <button className="btn sm" onClick={() => onOpenSystemTool('ncpa')}>
              {tr('Сетевые подключения (ncpa.cpl)', 'Network Adapters (ncpa.cpl)')}
            </button>
          </div>
        </div>
      </div>
    </>
  );
};
