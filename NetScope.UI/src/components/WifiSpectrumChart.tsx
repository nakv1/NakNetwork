import React, { useMemo, useState } from 'react';
import { ChannelScore, WifiBand, WifiNetworkInfo } from '../types';

interface Props {
  band: WifiBand;
  networks: WifiNetworkInfo[];
  channelScores: ChannelScore[];
  selectedBssid: string | null;
  onSelectNetwork: (net: WifiNetworkInfo) => void;
  smartHomeNoDfs: boolean;
}

const NEIGHBOR_COLORS = [
  '#6ea8fe',
  '#86d9a8',
  '#d299c2',
  '#f0a068',
  '#7cc9d8',
  '#c4b5fd',
  '#f38ba8',
  '#94a3b8',
];

export const WifiSpectrumChart: React.FC<Props> = ({
  band,
  networks,
  channelScores,
  selectedBssid,
  onSelectNetwork,
  smartHomeNoDfs,
}) => {
  const [hoveredBssid, setHoveredBssid] = useState<string | null>(null);

  const bandNetworks = useMemo(
    () =>
      networks
        .filter((n) => n.band === band && n.channel > 0)
        .sort((a, b) => a.rssiDbm - b.rssiDbm), // сильные поверх слабых
    [networks, band],
  );

  const W = 860;
  const H = 260;
  const padL = 46;
  const padR = 20;
  const padT = 22;
  const padB = 34;
  const plotW = W - padL - padR;
  const plotH = H - padT - padB;

  const is24 = band === 'Band24GHz';
  const minCh = is24 ? 0 : 30;
  const maxCh = is24 ? 14.5 : 170;
  const minRssi = -95;
  const maxRssi = -30;

  const xOf = (ch: number) => padL + ((ch - minCh) / (maxCh - minCh)) * plotW;
  const yOf = (rssi: number) => {
    const clamped = Math.max(minRssi, Math.min(maxRssi, rssi));
    return padT + ((maxRssi - clamped) / (maxRssi - minRssi)) * plotH;
  };

  const ticks = is24
    ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13]
    : [36, 40, 44, 48, 52, 60, 64, 100, 112, 128, 140, 149, 157, 165];

  const rssiGrid = [-40, -55, -70, -85];

  const hoveredNet = useMemo(
    () => bandNetworks.find((n) => n.bssid === hoveredBssid) ?? null,
    [bandNetworks, hoveredBssid],
  );

  return (
    <div>
      <div className="card" style={{ padding: '14px 16px' }}>
        <div className="card-header" style={{ marginBottom: 8 }}>
          <div>
            <h3 className="card-title">
              Спектр каналов {is24 ? '2,4 ГГц' : '5 ГГц'} ({bandNetworks.length} сетей)
            </h3>
            <div className="card-sub">
              Высота купола - сила сигнала (dBm), ширина - занятая полоса (20/40/80/160 МГц). Клик по куполу выбирает сеть.
            </div>
          </div>
          {hoveredNet && (
            <div className="pill accent">
              {hoveredNet.isHidden ? '<Скрытая>' : hoveredNet.ssid} - кан. {hoveredNet.channel} ({hoveredNet.channelWidthMhz} МГц), {hoveredNet.rssiDbm} dBm
            </div>
          )}
        </div>

        <svg
          viewBox={`0 0 ${W} ${H}`}
          style={{ width: '100%', height: 'auto', display: 'block' }}
        >
          <defs>
            <pattern
              id="dfsHatch"
              width="8"
              height="8"
              patternUnits="userSpaceOnUse"
              patternTransform="rotate(45)"
            >
              <line
                x1="0"
                y1="0"
                x2="0"
                y2="8"
                stroke="var(--warn)"
                strokeOpacity="0.22"
                strokeWidth="2"
              />
            </pattern>
          </defs>

          {/* Зона DFS на 5 ГГц */}
          {!is24 && (
            <g>
              <rect
                x={xOf(50)}
                y={padT}
                width={xOf(146) - xOf(50)}
                height={plotH}
                fill="url(#dfsHatch)"
                rx={4}
              />
              <text
                x={(xOf(50) + xOf(146)) / 2}
                y={padT + 14}
                textAnchor="middle"
                fontSize="10.5"
                fill="var(--warn)"
                opacity="0.85"
              >
                DFS-каналы 52 - 144 {smartHomeNoDfs ? '(исключены для ТВ / умного дома)' : '(разрешены)'}
              </text>
            </g>
          )}

          {/* Горизонтальная сетка RSSI */}
          {rssiGrid.map((db) => {
            const y = yOf(db);
            return (
              <g key={db}>
                <line
                  x1={padL}
                  y1={y}
                  x2={W - padR}
                  y2={y}
                  stroke="var(--border)"
                  strokeDasharray="3 4"
                />
                <text
                  x={padL - 7}
                  y={y + 3.5}
                  textAnchor="end"
                  fontSize="10"
                  fill="var(--muted)"
                  className="mono"
                >
                  {db}
                </text>
              </g>
            );
          })}

          {/* Ось X */}
          <line
            x1={padL}
            y1={padT + plotH}
            x2={W - padR}
            y2={padT + plotH}
            stroke="var(--border-strong)"
          />

          {ticks.map((ch) => {
            const x = xOf(ch);
            const highlight24 = is24 && (ch === 1 || ch === 6 || ch === 11);
            return (
              <g key={ch}>
                <line
                  x1={x}
                  y1={padT + plotH}
                  x2={x}
                  y2={padT + plotH + 5}
                  stroke={highlight24 ? 'var(--accent)' : 'var(--border-strong)'}
                />
                <text
                  x={x}
                  y={padT + plotH + 19}
                  textAnchor="middle"
                  fontSize="10.5"
                  fontWeight={highlight24 ? 650 : 400}
                  fill={highlight24 ? 'var(--accent-text)' : 'var(--muted)'}
                  className="mono"
                >
                  {ch}
                </text>
              </g>
            );
          })}

          {/* Купола сетей */}
          {bandNetworks.map((net, idx) => {
            const halfSpan = is24
              ? Math.max(1.8, (net.channelWidthMhz / 20) * 2.0)
              : Math.max(2.2, (net.channelWidthMhz / 20) * 2.0);
            const start =
              net.channelRangeStart > 0 && net.channelRangeEnd > net.channelRangeStart
                ? net.channelRangeStart - (is24 ? 0.2 : 0.8)
                : net.channel - halfSpan;
            const end =
              net.channelRangeEnd > 0 && net.channelRangeEnd > net.channelRangeStart
                ? net.channelRangeEnd + (is24 ? 0.2 : 0.8)
                : net.channel + halfSpan;

            const x1 = Math.max(padL, xOf(start));
            const x2 = Math.min(W - padR, xOf(end));
            const xm = (x1 + x2) / 2;
            const yb = padT + plotH;
            const yt = yOf(net.rssiDbm);
            // Контрольная точка кривой Безье чуть выше, чтобы вершина точно совпала с yt
            const yc = yb - (yb - yt) * 1.95;

            const isOwn = net.isConnected;
            const isSelected = net.bssid === selectedBssid;
            const isHovered = net.bssid === hoveredBssid;
            const color = isOwn
              ? 'var(--accent)'
              : net.isOwnCompanionDevice
                ? 'var(--info)'
                : NEIGHBOR_COLORS[idx % NEIGHBOR_COLORS.length];

            const fillOpacity = isOwn ? 0.22 : isSelected || isHovered ? 0.20 : 0.09;
            const strokeWidth = isOwn || isSelected || isHovered ? 2.2 : 1.3;
            const label = net.isHidden ? 'Скрытая' : net.ssid;
            const showLabel = isOwn || isSelected || isHovered || net.rssiDbm >= -74;

            return (
              <g
                key={net.bssid}
                style={{ cursor: 'pointer' }}
                onMouseEnter={() => setHoveredBssid(net.bssid)}
                onMouseLeave={() => setHoveredBssid((prev) => (prev === net.bssid ? null : prev))}
                onClick={() => onSelectNetwork(net)}
              >
                <path
                  d={`M ${x1.toFixed(1)} ${yb} Q ${xm.toFixed(1)} ${yc.toFixed(1)} ${x2.toFixed(1)} ${yb} Z`}
                  fill={color}
                  fillOpacity={fillOpacity}
                  stroke={color}
                  strokeWidth={strokeWidth}
                  strokeDasharray={net.isOwnCompanionDevice ? '4 3' : undefined}
                />
                {showLabel && (
                  <text
                    x={xm}
                    y={Math.max(padT + 11, yt - 5)}
                    textAnchor="middle"
                    fontSize={isOwn || isSelected ? '11' : '9.5'}
                    fontWeight={isOwn || isSelected ? 650 : 500}
                    fill={isOwn ? 'var(--accent-text)' : 'var(--text-sub)'}
                  >
                    {label.length > 18 ? label.slice(0, 16) + '...' : label}
                  </text>
                )}
              </g>
            );
          })}
        </svg>

        {bandNetworks.length === 0 && (
          <div className="empty-state" style={{ padding: '14px 0 4px' }}>
            В диапазоне {is24 ? '2,4 ГГц' : '5 ГГц'} сети пока не обнаружены.
          </div>
        )}
      </div>

      {/* Полоска чистоты каналов */}
      {channelScores.length > 0 && (
        <div className="card" style={{ marginTop: 12, padding: '12px 16px' }}>
          <div className="card-header" style={{ marginBottom: 8 }}>
            <h3 className="card-title">Оценка чистоты каналов (0 - 100)</h3>
            <span className="card-sub">
              Учитывает реальную мощность сигналов (RSSI) и перекрытие полос
            </span>
          </div>
          <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
            {channelScores.map((cs) => {
              const color = !cs.allowedInCurrentMode
                ? 'var(--muted)'
                : cs.score >= 75
                  ? 'var(--ok)'
                  : cs.score >= 45
                    ? 'var(--warn)'
                    : 'var(--crit)';
              return (
                <div
                  key={cs.channel}
                  style={{
                    minWidth: 56,
                    padding: '6px 8px',
                    borderRadius: 8,
                    border: '1px solid var(--border)',
                    background: 'var(--surface-2)',
                    opacity: cs.allowedInCurrentMode ? 1 : 0.45,
                    textAlign: 'center',
                  }}
                  title={`Канал ${cs.channel}: оценка ${cs.score}/100, пересечений ${cs.overlappingNetworksCount}${cs.isDfs ? ' (DFS)' : ''}`}
                >
                  <div className="mono" style={{ fontSize: 11, color: 'var(--muted)' }}>
                    Кан. {cs.channel}
                  </div>
                  <div className="mono" style={{ fontSize: 14, fontWeight: 650, color }}>
                    {cs.score}
                  </div>
                  {cs.isDfs && (
                    <div style={{ fontSize: 9.5, color: 'var(--warn)' }}>DFS</div>
                  )}
                </div>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
};
