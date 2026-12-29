import React from 'react';
import { AppInfo, AppSettings, PaletteName, ThemeMode, UiMode } from '../types';
import { IconExport, IconShield } from '../components/Icons';

interface Props {
  appInfo: AppInfo | null;
  settings: AppSettings;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onRestartAdmin: () => void;
  onOpenSystemTool: (target: 'location' | 'ncpa') => void;
  onExportReport: () => void;
}

const PALETTES: Array<{
  id: PaletteName;
  name: string;
  desc: string;
  swatches: string[];
}> = [
  {
    id: 'champagne',
    name: 'Шампань (Фирменная)',
    desc: 'Глубокий угольный фон, тёплая светлая бумага и матовое золото в стиле NakClean.',
    swatches: ['#0a0a0c', '#1c1c22', '#d6b26a', '#f6f4ef'],
  },
  {
    id: 'emerald',
    name: 'Графит и Изумруд',
    desc: 'Спокойный технический графит со сдержанным изумрудным акцентом.',
    swatches: ['#0b0e11', '#1b222a', '#2ebd85', '#f4f6f8'],
  },
  {
    id: 'mono',
    name: 'Монохром (Минимал)',
    desc: 'Строгий нейтральный чёрно-белый стиль без цветовых акцентов.',
    swatches: ['#0b0b0d', '#1d1d22', '#e4e4e7', '#f6f6f8'],
  },
];

export const SettingsView: React.FC<Props> = ({
  appInfo,
  settings,
  onUpdateSettings,
  onRestartAdmin,
  onOpenSystemTool,
  onExportReport,
}) => {
  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">Настройки и оформление</h1>
        </div>
      </div>

      <div className="page-body">
        {/* Оформление (палитры) */}
        <div className="card" style={{ marginBottom: 14 }}>
          <div className="card-header">
            <div>
              <h2 className="card-title">Вариант оформления</h2>
              <div className="card-sub">Выбери цветовую схему интерфейса - сохраняется автоматически</div>
            </div>
            <div className="seg-tabs">
              <button
                className={`seg-tab ${settings.theme === 'dark' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ theme: 'dark' as ThemeMode })}
              >
                Тёмная тема
              </button>
              <button
                className={`seg-tab ${settings.theme === 'light' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ theme: 'light' as ThemeMode })}
              >
                Светлая тема
              </button>
            </div>
          </div>

          <div className="palette-grid">
            {PALETTES.map((p) => {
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
                  <div style={{ fontWeight: 600, fontSize: 13.5, marginBottom: 4 }}>
                    {p.name}
                  </div>
                  <div style={{ fontSize: 12, color: 'var(--text-sub)' }}>{p.desc}</div>
                </button>
              );
            })}
          </div>
        </div>

        {/* Режим работы и советник */}
        <div className="two-col" style={{ marginBottom: 14 }}>
          <div className="card">
            <h3 className="card-title" style={{ marginBottom: 6 }}>Режим интерфейса</h3>
            <div className="card-sub" style={{ marginBottom: 12 }}>
              В «Обычном» режиме показаны главные столбцы и простые советы. В «Инженере» открываются все колонки таблицы Wi-Fi (как в WifiInfoView) и технические данные проверок.
            </div>
            <div className="seg-tabs">
              <button
                className={`seg-tab ${settings.mode === 'simple' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ mode: 'simple' as UiMode })}
              >
                Обычный
              </button>
              <button
                className={`seg-tab ${settings.mode === 'engineer' ? 'active' : ''}`}
                onClick={() => onUpdateSettings({ mode: 'engineer' as UiMode })}
              >
                Инженер (все данные)
              </button>
            </div>
          </div>

          <div className="card">
            <h3 className="card-title" style={{ marginBottom: 6 }}>Советник каналов Wi-Fi</h3>
            <div className="card-sub" style={{ marginBottom: 12 }}>
              Режим совместимости «Умный дом / ТВ» исключает DFS-каналы (52 - 144) на 5 ГГц, чтобы телевизоры и колонки не отваливались.
            </div>
            <label className="switch">
              <input
                type="checkbox"
                checked={settings.smartHomeNoDfs}
                onChange={(e) => onUpdateSettings({ smartHomeNoDfs: e.target.checked })}
              />
              Исключать DFS-каналы по умолчанию
            </label>
          </div>
        </div>

        {/* Система, права и файлы */}
        <div className="card">
          <div className="card-header">
            <div>
              <h3 className="card-title">Система, права и отчёт</h3>
              <div className="card-sub">
                NakNetwork v{appInfo?.version ?? '0.5.0'} · ПК {appInfo?.machineName ?? '-'}
              </div>
            </div>
            <div className="toolbar-group">
              {!appInfo?.isAdministrator && (
                <button className="btn primary" onClick={onRestartAdmin}>
                  <IconShield />
                  Запустить от администратора (UAC)
                </button>
              )}
              <button className="btn" onClick={onExportReport}>
                <IconExport />
                Экспорт отчёта JSON
              </button>
            </div>
          </div>

          <div className="detail-grid">
            <div>
              <div className="kv-label">Права процесса</div>
              <div className="kv-val">
                {appInfo?.isAdministrator ? 'Администратор (исправления доступны)' : 'Обычный пользователь'}
              </div>
            </div>
            <div>
              <div className="kv-label">Журнал откатов</div>
              <div className="kv-val mono" style={{ fontSize: 11.5, wordBreak: 'break-all' }}>
                {appInfo?.rollbackJournalPath ?? '-'}
              </div>
            </div>
            <div>
              <div className="kv-label">История «До / После»</div>
              <div className="kv-val mono" style={{ fontSize: 11.5, wordBreak: 'break-all' }}>
                {appInfo?.historyPath ?? '-'}
              </div>
            </div>
          </div>

          <div className="toolbar-group" style={{ marginTop: 14 }}>
            <button className="btn sm" onClick={() => onOpenSystemTool('location')}>
              Разрешение «Местоположение» Windows
            </button>
            <button className="btn sm" onClick={() => onOpenSystemTool('ncpa')}>
              Сетевые подключения (ncpa.cpl)
            </button>
          </div>
        </div>
      </div>
    </>
  );
};
