import React, { useEffect, useMemo, useState } from 'react';
import { useI18n } from '../i18n';
import { ChannelAdviceReport, WifiNetworkInfo } from '../types';
import { IconExternal, IconRefresh } from '../components/Icons';

interface Props {
  connectedNetwork?: WifiNetworkInfo | null;
  advice?: ChannelAdviceReport | null;
  gatewayIp?: string;
  scanningWifi?: boolean;
  onScanWifi?: () => void;
  onOpenRouter: (ip: string) => void;
}

type BrandId = 'tplink' | 'keenetic' | 'asus' | 'huawei' | 'xiaomi' | 'generic';
type GuideScenario = 'setup' | 'split' | 'mesh';

interface BrandGuide {
  id: BrandId;
  name: string;
  defaultUrl: string;
  navItems: string[];
  setupActiveNav: string;
  setupSteps: string[];
  splitMenuPath: string;
  splitOptionName: string;
  splitSteps: string[];
  meshSystemName: string;
  meshSteps: string[];
}

function detectBrand(vendor?: string, model?: string): BrandId {
  const txt = `${vendor ?? ''} ${model ?? ''}`.toLowerCase();
  if (txt.includes('tp-link') || txt.includes('archer') || txt.includes('mercusys')) return 'tplink';
  if (txt.includes('keenetic') || txt.includes('zyxel')) return 'keenetic';
  if (txt.includes('asus')) return 'asus';
  if (txt.includes('huawei') || txt.includes('honor')) return 'huawei';
  if (txt.includes('xiaomi') || txt.includes('redmi')) return 'xiaomi';
  return 'generic';
}

const BRANDS: BrandGuide[] = [
  {
    id: 'tplink',
    name: 'TP-Link',
    defaultUrl: 'http://192.168.0.1 или tplinkwifi.net',
    navItems: ['Карта сети', 'Интернет', 'Беспроводной режим', 'Дополнительно -> WPS', 'OneMesh / EasyMesh'],
    setupActiveNav: 'Беспроводной режим',
    setupSteps: [
      'Открой панель роутера -> вкладка «Дополнительные настройки» (Advanced) -> «Беспроводной режим» (Wireless) -> «Настройки беспроводного режима».',
      'Для 2,4 ГГц выстави режим 802.11b/g/n/ax, ширину строго 20 МГц и постоянный канал из тройки 1, 6 или 11 (не «Авто»).',
      'Для 5 ГГц выстави ширину 80 МГц и постоянный не-DFS канал (36, 40, 44 или 48 - чтобы ТВ и колонки не теряли сеть).',
      'В разделе «Дополнительные настройки -> Беспроводной режим -> WPS» отключи переключатель WPS.',
    ],
    splitMenuPath: 'Беспроводной режим -> Настройки беспроводного режима',
    splitOptionName: 'Smart Connect',
    splitSteps: [
      'Сними галочку «Smart Connect» (она склеивает 2,4 и 5 ГГц в одно имя сети).',
      'Появятся две отдельные вкладки: 2,4 ГГц и 5 ГГц.',
      'Для 5 ГГц допиши в конце имени сети «_5G» (например Home_5G), сохрани настройки и переподключи ноутбук и телефоны к 5 ГГц.',
    ],
    meshSystemName: 'TP-Link OneMesh / EasyMesh и репитеры RE',
    meshSteps: [
      'Почему репитер слетает: если на роутере стоит канал «Авто», роутер меняет канал (или прыгает на DFS), а старый репитер теряет связь и начинает раздавать «пустой» Wi-Fi без интернета.',
      'Зажми кнопку Reset на репитере на 5-8 секунд, пока не мигнут индикаторы, затем подключи его заново через веб-панель (tplinkrepeater.net) или приложение Tether.',
      'В настройках основного роутера TP-Link закрепи постоянный канал (2,4 ГГц: 1/6/11; 5 ГГц: 36-48 без DFS).',
      'Ставь репитер НЕ в дальней комнате со слабым сигналом, а ровно посередине между роутером и дальней комнатой (где сигнал от главного роутера ещё -60..-68 dBm).',
    ],
  },
  {
    id: 'keenetic',
    name: 'Keenetic',
    defaultUrl: 'http://192.168.1.1 или my.keenetic.net',
    navItems: ['Системный монитор', 'Домашняя сеть', 'Wi-Fi-система (Mesh)', 'Беспроводная сеть', 'Общие настройки'],
    setupActiveNav: 'Домашняя сеть',
    setupSteps: [
      'Открой my.keenetic.net -> «Мои сети и Wi-Fi» -> «Домашняя сеть».',
      'В блоке «Беспроводная сеть 2,4 ГГц» выбери ширину канала 20 МГц и конкретный канал (1, 6 или 11) вместо «Авто».',
      'В блоке «Беспроводная сеть 5 ГГц» выбери ширину 80 МГц и постоянный канал 36, 40, 44 или 48 (без DFS).',
      'Отключи WPS (кнопка быстрого подключения) и включи шифрование WPA2-PSK (или WPA2/WPA3-PSK, если все устройства новые).',
    ],
    splitMenuPath: 'Мои сети и Wi-Fi -> Домашняя сеть -> Band Steering',
    splitOptionName: 'Band Steering / Общее имя 2,4 и 5 ГГц',
    splitSteps: [
      'На Keenetic часто по умолчанию 2,4 и 5 ГГц склеены в один SSID с Band Steering - из-за этого устройства за стеной или через репитер залипают на медленном 2,4 ГГц.',
      'В разделе «Домашняя сеть» переведи «Band Steering» в «Выкл» (или «Отдавать предпочтение 5 ГГц», если нужен единый роуминг).',
      'Для гарантированной высокой скорости лучше задать разные имена сети: например MyHome (для 2,4 ГГц и умного дома) и MyHome_5G (для ноутбука, ТВ и смартфонов).',
    ],
    meshSystemName: 'Keenetic Wi-Fi-система (Mesh) и ретрансляторы',
    meshSteps: [
      'Почему репитеры Keenetic работают «в соло» без интернета: узел потерял синхронизацию с главным роутером (контроллером) после сброса, обновления KeeneticOS или переключения основного роутера на DFS-канал.',
      'Проверь переключатель на корпусе ретранслятора: он должен стоять в положении «Ретранслятор» (B / Extender), а не «Роутер».',
      'Сбрось отвалившийся ретранслятор кнопкой Reset (10 сек), подключи его на 2 минуты патч-кордом (кабелем) к главному Keenetic -> зайди в «Wi-Fi-система» -> нажми «Захватить» (Acquire). После захвата кабель можно отключить и перенести ретранслятор в комнату.',
      'Если есть возможность - соедини ретрансляторы кабелем Ethernet к главному роутеру (проводной backhaul): скорость не режется вдвое и узлы никогда не слетают.',
      'На главном Keenetic обязательно обнови KeeneticOS на всех узлах до одной версии и зафиксируй на 5 ГГц канал 36-48 (не DFS).',
    ],
  },
  {
    id: 'asus',
    name: 'ASUS',
    defaultUrl: 'http://192.168.1.1 или router.asus.com',
    navItems: ['Карта сети', 'AiMesh', 'Беспроводная сеть', 'Локальная сеть', 'Администрирование'],
    setupActiveNav: 'Беспроводная сеть',
    setupSteps: [
      'Открой router.asus.com -> «Беспроводная сеть» (Wireless) -> «Общие» (General).',
      'На 2,4 ГГц задай ширину канала 20 МГц и постоянный канал 1, 6 или 11.',
      'На 5 ГГц задай ширину 80 МГц, канал 36-48 и сними галочку «Автоматический выбор канала включая DFS».',
      'Во вкладке «WPS» выключи переключатель WPS.',
    ],
    splitMenuPath: 'Беспроводная сеть -> Общие',
    splitOptionName: 'Включить Smart Connect',
    splitSteps: [
      'Переведи «Включить Smart Connect» в положение «Выкл».',
      'Выбери диапазон 5 ГГц в выпадающем списке и добавь к имени сети «_5G», затем нажми «Применить».',
    ],
    meshSystemName: 'ASUS AiMesh и репитеры',
    meshSteps: [
      'Для узлов AiMesh проверь, что на главном роутере отключены DFS-каналы и включена одна версия прошивки.',
      'Если узел отвалился - удали его в разделе «AiMesh», сбрось кнопкой Reset и добавь заново рядом с главным роутером.',
    ],
  },
  {
    id: 'huawei',
    name: 'Huawei / Honor',
    defaultUrl: 'http://192.168.3.1',
    navItems: ['Главная', 'Интернет', 'Моя сеть Wi-Fi', 'Устройства', 'Дополнительные функции'],
    setupActiveNav: 'Моя сеть Wi-Fi',
    setupSteps: [
      'Открой 192.168.3.1 -> «Дополнительные функции» -> «Настройки Wi-Fi» -> «Дополнительные настройки Wi-Fi».',
      'Для 2,4 ГГц выстави ширину 20 МГц и канал 1, 6 или 11.',
      'Для 5 ГГц выстави ширину 80 МГц и канал 36, 40, 44 или 48.',
    ],
    splitMenuPath: 'Моя сеть Wi-Fi',
    splitOptionName: 'Приоритет 5 ГГц (объединение сетей)',
    splitSteps: [
      'Отключи переключатель «Приоритет 5 ГГц» - сразу появятся отдельные настройки для 2,4 ГГц и 5 ГГц.',
      'Назови 5 ГГц сеть с суффиксом «_5G» и нажми «Сохранить».',
    ],
    meshSystemName: 'Huawei HarmonyOS Mesh+ / HiLink',
    meshSteps: [
      'Если ведомый роутер перестал видеть главный - сбрось его кнопкой Reset и нажми кнопку H/HiLink на главном роутере, поставив их в 1 метре друг от друга.',
      'После синхронизации перенеси второй узел в точку, где сигнал от главного не ниже -68 dBm.',
    ],
  },
  {
    id: 'xiaomi',
    name: 'Xiaomi / Redmi',
    defaultUrl: 'http://192.168.31.1 или miwifi.com',
    navItems: ['Состояние', 'Настройки Wi-Fi', 'Настройки сети', 'Безопасность', 'Mesh-сеть'],
    setupActiveNav: 'Настройки Wi-Fi',
    setupSteps: [
      'Открой 192.168.31.1 -> «Настройки» -> «Настройки Wi-Fi».',
      'Для 2,4 ГГц поставь ширину 20 МГц и фиксированный канал (1, 6 или 11).',
      'Для 5 ГГц поставь ширину 80 МГц и канал 36-48 (избегай 52-144).',
    ],
    splitMenuPath: 'Настройки -> Настройки Wi-Fi',
    splitOptionName: 'Двухдиапазонный режим (Wi-Fi Dual-Band)',
    splitSteps: [
      'Отключи переключатель «Двухдиапазонный режим» (объединение 2,4 и 5 ГГц).',
      'Задай отдельное имя для 5 ГГц (с «_5G») и сохрани.',
    ],
    meshSystemName: 'Xiaomi Mesh и репитеры Mi Wi-Fi Range Extender',
    meshSteps: [
      'Старые USB/розеточные репитеры Xiaomi работают только на 2,4 ГГц и сильно режут скорость - лучше подключать через Mesh или второй роутер кабелем.',
      'После смены канала или пароля на основном роутере репитер Xiaomi нужно сбросить и привязать заново в Mi Home.',
    ],
  },
  {
    id: 'generic',
    name: 'Другой / Провайдерский',
    defaultUrl: 'Обычно 192.168.0.1 или 192.168.1.1',
    navItems: ['Статус', 'WAN / Интернет', 'Wi-Fi 2.4 ГГц', 'Wi-Fi 5 ГГц', 'Безопасность / WPS'],
    setupActiveNav: 'Wi-Fi 2.4 ГГц / 5 ГГц',
    setupSteps: [
      'Найди адрес и пароль на наклейке снизу роутера (или нажми кнопку «Открыть роутер» выше).',
      'Для 2,4 ГГц всегда ставь ширину 20 МГц и канал 1, 6 или 11.',
      'Для 5 ГГц ставь ширину 80 МГц и не-DFS канал 36, 40, 44 или 48.',
      'Выключи WPS и проверь, что шифрование стоит WPA2-PSK (AES/CCMP).',
    ],
    splitMenuPath: 'Раздел Wi-Fi / Wireless -> Band Steering / Smart Connect',
    splitOptionName: 'Band Steering / Smart Connect / Единый SSID',
    splitSteps: [
      'Отключи объединение диапазонов и задай разные имена: Home и Home_5G.',
      'Подключи быстрые устройства (ноутбук, телефон, ТВ) к сети _5G, а умный дом и дальние устройства оставь на 2,4 ГГц.',
    ],
    meshSystemName: 'Обычные репитеры и точки доступа',
    meshSteps: [
      'Любой обычный репитер режет скорость Wi-Fi минимум вдвое (один радиомодуль и принимает, и отдаёт). Если нужен быстрый интернет в дальней комнате - веди кабель и ставь второй роутер в режим «Точка доступа» (AP Mode) с отключённым DHCP.',
      'Если репитер раздаёт Wi-Fi, но интернета нет - проверь, не сменил ли основной роутер канал (особенно на DFS) и не включился ли DHCP-сервер на самом репитере.',
    ],
  },
];

export const RouterGuideView: React.FC<Props> = ({
  connectedNetwork,
  advice,
  gatewayIp,
  scanningWifi,
  onScanWifi,
  onOpenRouter,
}) => {
  const { tr } = useI18n();
  const detectedBrand = useMemo(
    () => detectBrand(connectedNetwork?.vendor, connectedNetwork?.routerModel),
    [connectedNetwork?.vendor, connectedNetwork?.routerModel],
  );

  const [brandId, setBrandId] = useState<BrandId>(detectedBrand);
  const [scenario, setScenario] = useState<GuideScenario>('setup');

  useEffect(() => {
    setBrandId(detectedBrand);
  }, [detectedBrand]);

  const guide = BRANDS.find((b) => b.id === brandId) ?? BRANDS[0];
  const hasScanned24 = Boolean(
    advice?.band24 &&
      (advice.band24.ownBssid || advice.band24.channelScores.some((c) => c.directNetworksCount > 0)),
  );
  const hasScanned5 = Boolean(
    advice?.band5 &&
      (advice.band5.ownBssid || advice.band5.channelScores.some((c) => c.directNetworksCount > 0)),
  );
  const rec24Label = hasScanned24 && advice?.band24
    ? `${tr('Кан.', 'Ch')} ${advice.band24.recommendedChannel} · ${advice.band24.recommendedWidthMhz} ${tr('МГц', 'MHz')}`
    : tr('Сначала просканируй эфир', 'Scan Wi-Fi first');
  const rec5Label = hasScanned5 && advice?.band5
    ? `${tr('Кан.', 'Ch')} ${advice.band5.recommendedChannel} · ${advice.band5.recommendedWidthMhz} ${tr('МГц', 'MHz')}`
    : tr('Сначала просканируй эфир', 'Scan Wi-Fi first');

  return (
    <>
      <div className="page-header">
        <div className="page-title-block">
          <h1 className="page-title">{tr('Настройка роутера', 'Router Setup Guide')}</h1>
          <div className="page-subtitle">
            {tr(
              'Пошаговые схемы меню под твой роутер, разделение 2,4/5 ГГц и ремонт слетающих репитеров',
              'Step-by-step menu settings for your router, splitting 2.4/5 GHz, and fixing dropped repeaters',
            )}
          </div>
        </div>

        <div className="page-actions">
          {gatewayIp && (
            <button className="btn primary" onClick={() => onOpenRouter(gatewayIp)}>
              <IconExternal />
              {tr(`Открыть роутер (${gatewayIp})`, `Open Router (${gatewayIp})`)}
            </button>
          )}
        </div>
      </div>

      <div className="subtabs-bar">
        <button className={`subtab ${scenario === 'setup' ? 'active' : ''}`} onClick={() => setScenario('setup')}>
          {tr('Настройка с нуля', 'Clean Setup')}
        </button>
        <button className={`subtab ${scenario === 'split' ? 'active' : ''}`} onClick={() => setScenario('split')}>
          {tr('Разделить 2,4 и 5 ГГц', 'Split 2.4 & 5 GHz')}
        </button>
        <button className={`subtab ${scenario === 'mesh' ? 'active' : ''}`} onClick={() => setScenario('mesh')}>
          {tr('Репитеры и Mesh', 'Repeaters & Mesh')}
        </button>
      </div>

      <div className="page-body">
        <div className="banner" style={{ marginBottom: 12 }}>
          <div>
            <strong>
              {connectedNetwork
                ? `${tr('Определён роутер:', 'Detected router:')} ${connectedNetwork.vendor}${connectedNetwork.routerModel ? ` (${connectedNetwork.routerModel})` : ''}`
                : tr('Выбери марку роутера ниже', 'Select your router brand below')}
            </strong>
            <div className="card-sub">
              {tr('Вход в панель:', 'Admin panel:')} <span className="mono">{gatewayIp ? `http://${gatewayIp}` : guide.defaultUrl}</span>
            </div>
          </div>

          <div className="seg-tabs" style={{ flexWrap: 'wrap' }}>
            {BRANDS.map((b) => (
              <button
                key={b.id}
                className={`seg-tab ${brandId === b.id ? 'active' : ''}`}
                onClick={() => setBrandId(b.id)}
              >
                {b.name}
              </button>
            ))}
          </div>
        </div>

        {/* ===== СЦЕНАРИЙ 1: НАСТРОЙКА С НУЛЯ + СХЕМА ИНТЕРФЕЙСА ===== */}
        {scenario === 'setup' && (
          <div className="two-col">
            <div className="card">
              <h3 className="card-title" style={{ marginBottom: 10 }}>
                Пошаговая настройка {guide.name}
              </h3>
              <ol style={{ margin: 0, paddingLeft: 18, display: 'flex', flexDirection: 'column', gap: 9, fontSize: 12.5, color: 'var(--text-sub)' }}>
                {guide.setupSteps.map((st, i) => (
                  <li key={i} style={{ paddingLeft: 4 }}>{st}</li>
                ))}
              </ol>
            </div>

            <div className="card">
              <div className="card-header" style={{ marginBottom: 4 }}>
                <div>
                  <h3 className="card-title">
                    {tr(`Что выставить в меню ${guide.name} (под твой эфир)`, `Recommended ${guide.name} settings (from your scan)`)}
                  </h3>
                  <div className="card-sub">
                    {hasScanned24 && hasScanned5
                      ? tr('Значения каналов подставлены автоматически из анализа твоего Wi-Fi эфира', 'Channel values are auto-filled from your live Wi-Fi scan')
                      : tr('Для точного подбора каналов на 2,4 и 5 ГГц сначала выполни активный скан Wi-Fi', 'Run an active Wi-Fi scan first to compute best 2.4 & 5 GHz channels')}
                  </div>
                </div>
                {(!hasScanned24 || !hasScanned5) && onScanWifi && (
                  <button className="btn sm primary" disabled={scanningWifi} onClick={onScanWifi}>
                    <IconRefresh className={scanningWifi ? 'spin' : undefined} />
                    {scanningWifi ? tr('Сканирую...', 'Scanning...') : tr('Просканировать эфир', 'Scan Wi-Fi')}
                  </button>
                )}
              </div>

              <div className="router-mock">
                <div className="router-mock-bar">
                  <span className="mono">{guide.name} Web UI - {gatewayIp || '192.168.0.1'}</span>
                  <span>{guide.setupActiveNav}</span>
                </div>
                <div className="router-mock-body">
                  <div className="router-mock-nav">
                    {guide.navItems.map((nav) => (
                      <div
                        key={nav}
                        className={`router-mock-nav-item ${nav === guide.setupActiveNav ? 'active' : ''}`}
                      >
                        {nav}
                      </div>
                    ))}
                  </div>
                  <div className="router-mock-fields">
                    <div className="router-mock-row">
                      <span>2,4 ГГц - Канал / Ширина</span>
                      <span className="router-mock-val mono">{rec24Label}</span>
                    </div>
                    <div className="router-mock-row">
                      <span>5 ГГц - Канал / Ширина</span>
                      <span className="router-mock-val mono">{rec5Label}</span>
                    </div>
                    <div className="router-mock-row">
                      <span>Защита (Security)</span>
                      <span className="router-mock-val mono">WPA2-PSK (AES)</span>
                    </div>
                    <div className="router-mock-row">
                      <span>{guide.splitOptionName}</span>
                      <span className="router-mock-val">Выкл (разные имена)</span>
                    </div>
                    <div className="router-mock-row">
                      <span>WPS (PIN-код)</span>
                      <span className="router-mock-val">Выкл</span>
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        )}

        {/* ===== СЦЕНАРИЙ 2: РАЗДЕЛЕНИЕ 2.4 И 5 ГГЦ ===== */}
        {scenario === 'split' && (
          <div className="two-col">
            <div className="card">
              <h3 className="card-title" style={{ marginBottom: 8 }}>
                Почему одна общая сеть часто тормозит
              </h3>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 8, fontSize: 12.5, color: 'var(--text-sub)' }}>
                <div>
                  Когда 2,4 и 5 ГГц объединены под одним именем (Smart Connect / Band Steering), роутер сам решает, куда перекинуть телефон или ноутбук.
                </div>
                <div>
                  Стоит отойти за стену или подключиться через репитер - устройство падает на 2,4 ГГц (где скорость в многоквартирном доме часто 15-35 Мбит/с) и потом <strong>не возвращается обратно на быстрый 5 ГГц</strong>.
                </div>
                <div>
                  Разделение на два имени (<strong>Home</strong> для 2,4 ГГц / умного дома и <strong>Home_5G</strong> для ПК и смартфонов) полностью решает эту проблему.
                </div>
              </div>
            </div>

            <div className="card">
              <h3 className="card-title" style={{ marginBottom: 4 }}>
                Как разделить на {guide.name}
              </h3>
              <div className="card-sub" style={{ marginBottom: 10 }}>
                Путь: {guide.splitMenuPath} · Пункт: <strong>{guide.splitOptionName}</strong>
              </div>
              <ol style={{ margin: 0, paddingLeft: 18, display: 'flex', flexDirection: 'column', gap: 8, fontSize: 12.5, color: 'var(--text-sub)' }}>
                {guide.splitSteps.map((st, i) => (
                  <li key={i} style={{ paddingLeft: 4 }}>{st}</li>
                ))}
              </ol>
            </div>
          </div>
        )}

        {/* ===== СЦЕНАРИЙ 3: РЕПИТЕРЫ И MESH ===== */}
        {scenario === 'mesh' && (
          <div className="card">
            <div className="card-header">
              <div>
                <h3 className="card-title">{guide.meshSystemName}</h3>
                <div className="card-sub">
                  Почему репитеры раздают сеть «в соло» без интернета и как связать их надёжно
                </div>
              </div>
            </div>

            <ol style={{ margin: 0, paddingLeft: 18, display: 'flex', flexDirection: 'column', gap: 10, fontSize: 12.5, color: 'var(--text-sub)' }}>
              {guide.meshSteps.map((st, i) => (
                <li key={i} style={{ paddingLeft: 4 }}>{st}</li>
              ))}
            </ol>

            <div className="banner" style={{ marginTop: 14, marginBottom: 0 }}>
              <span>
                <strong>Золотое правило для репитеров:</strong> если главный роутер стоит на автоканале и прыгнул на DFS (52-144), половина репитеров отваливается. Всегда фиксируй постоянный канал 36, 40, 44 или 48 на 5 ГГц.
              </span>
            </div>
          </div>
        )}
      </div>
    </>
  );
};
