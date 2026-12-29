import React, { useEffect, useState } from 'react';
import { bridge } from '../bridge';
import { useI18n } from '../i18n';
import { ReleaseNotesResult, UpdateCheckResult, UpdateProgressEvent } from '../types';
import { IconClose, IconGithub, IconRefresh, IconSparkles } from './Icons';

interface Props {
  open: boolean;
  version: string;
  updateInfo: UpdateCheckResult | null;
  checkingUpdate: boolean;
  initialShowNotes?: boolean;
  onClose: () => void;
  onCheckUpdate: () => Promise<void>;
  onNotice: (msg: string) => void;
}

export const AboutModal: React.FC<Props> = ({
  open,
  version,
  updateInfo,
  checkingUpdate,
  initialShowNotes = false,
  onClose,
  onCheckUpdate,
  onNotice,
}) => {
  const { tr } = useI18n();
  const [installing, setInstalling] = useState(false);
  const [progress, setProgress] = useState<UpdateProgressEvent | null>(null);
  const [showNotes, setShowNotes] = useState(initialShowNotes);
  const [notesLoading, setNotesLoading] = useState(false);
  const [notes, setNotes] = useState<ReleaseNotesResult | null>(null);

  useEffect(() => {
    setShowNotes(initialShowNotes);
  }, [initialShowNotes]);

  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !installing) onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, installing, onClose]);

  useEffect(() => {
    return bridge.on<UpdateProgressEvent>('update.progress', (ev) => {
      setProgress(ev);
    });
  }, []);

  useEffect(() => {
    if (!open || !showNotes || notes || notesLoading) return;
    setNotesLoading(true);
    bridge
      .invoke<ReleaseNotesResult | null>('update.notes', { version })
      .then((res) => setNotes(res))
      .catch(() => setNotes(null))
      .finally(() => setNotesLoading(false));
  }, [open, showNotes, notes, notesLoading, version]);

  if (!open) return null;

  const openGithub = async (url: string) => {
    try {
      await bridge.invoke('app.openUrl', { url });
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Не удалось открыть GitHub', 'Failed to open GitHub'));
    }
  };

  const handleInstallUpdate = async () => {
    setInstalling(true);
    setProgress({ percent: 2, stage: tr('Подготовка к обновлению...', 'Preparing update...') });
    try {
      const res = await bridge.invoke<{ started: boolean; openedBrowser?: boolean; message: string }>('update.install');
      onNotice(res.message);
      if (!res.started) {
        setInstalling(false);
        setProgress(null);
      }
    } catch (err) {
      onNotice(err instanceof Error ? err.message : tr('Ошибка установки обновления', 'Update installation failed'));
      setInstalling(false);
      setProgress(null);
    }
  };

  return (
    <div
      className="about-backdrop"
      onClick={() => {
        if (!installing) onClose();
      }}
    >
      <div className="about-modal" onClick={(e) => e.stopPropagation()} role="dialog" aria-modal="true">
        {!installing && (
          <button className="about-close" title={tr('Закрыть', 'Close')} onClick={onClose}>
            <IconClose size={16} />
          </button>
        )}

        <div className="about-icon-wrap" aria-hidden="true">
          <svg width="80" height="80" viewBox="0 0 100 100">
            <defs>
              <linearGradient id="nkAboutBg" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#272b36" />
                <stop offset="100%" stopColor="#0b0c11" />
              </linearGradient>
              <radialGradient id="nkAboutGlow" cx="50%" cy="72%" r="52%">
                <stop offset="0%" stopColor="#e8bc56" stopOpacity="0.42" />
                <stop offset="100%" stopColor="#e8bc56" stopOpacity="0" />
              </radialGradient>
              <linearGradient id="nkAboutGold" x1="0" y1="0" x2="1" y2="1">
                <stop offset="0%" stopColor="#fce292" />
                <stop offset="100%" stopColor="#d6a030" />
              </linearGradient>
            </defs>
            <rect x="4" y="4" width="92" height="92" rx="22" fill="url(#nkAboutBg)" stroke="rgba(224,182,82,0.58)" strokeWidth="2" />
            <rect x="4" y="4" width="92" height="92" rx="22" fill="url(#nkAboutGlow)" />
            <path d="M23 44 A36 36 0 0 1 77 44" fill="none" stroke="#ffffff" strokeWidth="7.2" strokeLinecap="round" />
            <path d="M32.5 55 A24 24 0 0 1 67.5 55" fill="none" stroke="url(#nkAboutGold)" strokeWidth="7.2" strokeLinecap="round" />
            <path d="M40.8 65 A13 13 0 0 1 59.2 65" fill="none" stroke="#ffffff" strokeWidth="6.8" strokeLinecap="round" />
            <circle cx="50" cy="74.5" r="5.6" fill="url(#nkAboutGold)" />
          </svg>
        </div>

        <h2 className="about-name">NakNetwork</h2>
        <div className="about-tagline">
          {tr('Честная диагностика Wi-Fi и сети Windows', 'Honest Windows Wi-Fi & network diagnostics')}
        </div>

        <div className="about-version-pill">v{version}</div>
        <div className="about-author">{tr('Сделано by nak', 'Made by nak')}</div>

        <div className="about-actions">
          <button
            className="about-pill-btn github"
            onClick={() => void openGithub('https://github.com/nakv1/NakNetwork')}
          >
            <IconGithub size={16} />
            github.com/nakv1
          </button>

          {installing ? (
            <div className="update-box">
              <div className="update-box-head">
                <span>{progress?.stage || tr('Обновление NakNetwork...', 'Updating NakNetwork...')}</span>
                <span className="mono">{progress && progress.percent >= 0 ? `${progress.percent}%` : '...'}</span>
              </div>
              <div style={{ fontSize: 12, color: 'var(--text-sub)' }}>
                {tr(
                  'Проверка SHA-256 и автоматический перезапуск без повторного UAC',
                  'SHA-256 verification and seamless restart without extra UAC prompt',
                )}
              </div>
              <div className="update-progress-track">
                <div
                  className="update-progress-bar"
                  style={{ width: `${Math.max(4, progress?.percent ?? 10)}%` }}
                />
              </div>
            </div>
          ) : updateInfo?.available ? (
            <div className="update-box">
              <div className="update-box-head">
                <span>{tr(`Доступна версия v${updateInfo.latestVersion}`, `Version v${updateInfo.latestVersion} available`)}</span>
                <span style={{ fontSize: 11.5, opacity: 0.85 }}>{tr('SHA-256 проверка', 'SHA-256 verified')}</span>
              </div>
              {updateInfo.releaseNotes.length > 0 && (
                <div style={{ fontSize: 12.5, color: 'var(--text-sub)', marginBottom: 10 }}>
                  {updateInfo.releaseNotes[0]}
                </div>
              )}
              <button
                className="about-pill-btn primary"
                style={{ width: '100%' }}
                onClick={() => void handleInstallUpdate()}
              >
                {updateInfo.canSelfUpdate
                  ? tr(`Обновить до v${updateInfo.latestVersion} автоматически`, `Update to v${updateInfo.latestVersion} automatically`)
                  : tr(`Скачать v${updateInfo.latestVersion} на GitHub`, `Download v${updateInfo.latestVersion} on GitHub`)}
              </button>
            </div>
          ) : (
            <>
              <button
                className="about-pill-btn"
                disabled={checkingUpdate}
                onClick={() => void onCheckUpdate()}
              >
                {checkingUpdate && <IconRefresh className="spin" size={14} />}
                {checkingUpdate
                  ? tr('Проверяю GitHub...', 'Checking GitHub...')
                  : tr('Проверить обновления', 'Check for updates')}
              </button>
              {updateInfo?.checked && !updateInfo.available && (
                <div className="update-ok-note">
                  {tr('Установлена актуальная версия (автопроверка включена)', 'You are up to date (auto-check enabled)')}
                </div>
              )}
              {updateInfo?.errorMessage && (
                <div style={{ fontSize: 12, color: 'var(--warn)' }}>{updateInfo.errorMessage}</div>
              )}
            </>
          )}

          <button
            className="about-pill-btn subtle"
            disabled={installing}
            onClick={() => setShowNotes((v) => !v)}
          >
            <IconSparkles size={14} />
            {tr('Что нового', "What's new")}
          </button>

          {showNotes && (
            <div className="changelog-box">
              <div className="changelog-head">
                <strong>{tr(`Что нового в v${notes?.version ?? version}`, `What's new in v${notes?.version ?? version}`)}</strong>
                {notes?.url && (
                  <button
                    className="changelog-link"
                    onClick={() => void openGithub(notes.url)}
                  >
                    {tr('На GitHub', 'On GitHub')}
                  </button>
                )}
              </div>
              {notesLoading ? (
                <div style={{ fontSize: 12.5, color: 'var(--muted)', marginTop: 6 }}>
                  {tr('Загружаю список изменений с GitHub...', 'Loading release notes from GitHub...')}
                </div>
              ) : notes && notes.items.length > 0 ? (
                <ul>
                  {notes.items.slice(0, 6).map((item, idx) => (
                    <li key={idx}>{item}</li>
                  ))}
                </ul>
              ) : (
                <div style={{ fontSize: 12.5, color: 'var(--muted)', marginTop: 6 }}>
                  {tr('Не удалось загрузить список изменений (проверь доступ к GitHub).', 'Could not load release notes (check GitHub access).')}
                </div>
              )}
            </div>
          )}
        </div>

        <div className="about-copy">
          {tr('© 2026 nak (github.com/nakv1) · Все права защищены', '© 2026 nak (github.com/nakv1) · All rights reserved')}
        </div>
      </div>
    </div>
  );
};
