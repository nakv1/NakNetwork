import React, { createContext, useContext } from 'react';
import { LanguageCode } from './types';

interface I18nContextValue {
  lang: LanguageCode;
  tr: (ru: string, en: string) => string;
}

const I18nContext = createContext<I18nContextValue>({
  lang: 'ru',
  tr: (ru) => ru,
});

export const I18nProvider: React.FC<{ lang: LanguageCode; children: React.ReactNode }> = ({
  lang,
  children,
}) => {
  const tr = (ru: string, en: string) => (lang === 'en' ? en : ru);
  return <I18nContext.Provider value={{ lang, tr }}>{children}</I18nContext.Provider>;
};

export function useI18n() {
  return useContext(I18nContext);
}

export function formatPresetName(name: string, lang: LanguageCode): string {
  if (lang !== 'en') return name;
  if (name === 'Авто (DHCP)') return 'Auto (DHCP)';
  if (name === 'Свой DNS') return 'Custom DNS';
  if (name === 'Яндекс.DNS' || name === 'Яндекс DNS') return 'Yandex DNS';
  return name;
}
