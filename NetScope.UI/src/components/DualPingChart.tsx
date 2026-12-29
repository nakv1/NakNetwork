import React from 'react';
import { useI18n } from '../i18n';
import { DualPingSample } from '../types';

interface Props {
  samples: DualPingSample[];
}

export const DualPingChart: React.FC<Props> = ({ samples }) => {
  const { tr } = useI18n();
  const width = 860;
  const height = 220;
  const padL = 44;
  const padR = 16;
  const padT = 16;
  const padB = 26;
  const plotW = width - padL - padR;
  const plotH = height - padT - padB;

  const allValues: number[] = [];
  for (const s of samples) {
    if (s.routerMs != null) allValues.push(s.routerMs);
    if (s.internetMs != null) allValues.push(s.internetMs);
  }

  const maxVal = Math.max(40, Math.ceil((allValues.length > 0 ? Math.max(...allValues) : 40) * 1.18 / 10) * 10);
  const slots = Math.max(samples.length, 30);

  const toX = (idx: number) =>
    samples.length <= 1 ? padL : padL + (idx / Math.max(1, slots - 1)) * plotW;

  const toY = (val: number) => padT + plotH - (Math.min(maxVal, Math.max(0, val)) / maxVal) * plotH;

  const buildSegments = (getter: (s: DualPingSample) => number | null | undefined) => {
    const segs: string[] = [];
    let current: string[] = [];
    samples.forEach((s, i) => {
      const v = getter(s);
      if (v == null) {
        if (current.length > 0) {
          segs.push(current.join(' '));
          current = [];
        }
      } else {
        current.push(`${toX(i).toFixed(1)},${toY(v).toFixed(1)}`);
      }
    });
    if (current.length > 0) segs.push(current.join(' '));
    return segs;
  };

  const routerSegs = buildSegments((s) => s.routerMs);
  const inetSegs = buildSegments((s) => s.internetMs);
  const gridTicks = [0, 0.25, 0.5, 0.75, 1];

  return (
    <div style={{ width: '100%', overflowX: 'auto' }}>
      <svg
        viewBox={`0 0 ${width} ${height}`}
        style={{ width: '100%', height: 'auto', display: 'block', minHeight: 190 }}
      >
        {gridTicks.map((t) => {
          const y = padT + plotH * (1 - t);
          const ms = Math.round(maxVal * t);
          return (
            <g key={t}>
              <line
                x1={padL}
                y1={y}
                x2={width - padR}
                y2={y}
                stroke="var(--border)"
                strokeDasharray={t === 0 ? undefined : '3 4'}
              />
              <text
                x={padL - 8}
                y={y + 4}
                textAnchor="end"
                fill="var(--muted)"
                fontSize="11"
                fontFamily="Cascadia Mono, Consolas, monospace"
              >
                {ms}
              </text>
            </g>
          );
        })}

        {/* Линия Интернета (золотой / акцент) */}
        {inetSegs.map((pts, i) => (
          <polyline
            key={`inet-${i}`}
            fill="none"
            stroke="var(--accent)"
            strokeWidth="2.2"
            strokeLinejoin="round"
            strokeLinecap="round"
            points={pts}
          />
        ))}

        {/* Линия Роутера (зелёная / ок) */}
        {routerSegs.map((pts, i) => (
          <polyline
            key={`rtr-${i}`}
            fill="none"
            stroke="var(--ok)"
            strokeWidth="2.2"
            strokeLinejoin="round"
            strokeLinecap="round"
            points={pts}
          />
        ))}

        {/* Маркеры потерь (красные точки сверху/снизу) */}
        {samples.map((s, i) => {
          const x = toX(i);
          return (
            <g key={`loss-${s.sequence}`}>
              {s.routerTarget && s.routerMs == null && (
                <circle cx={x} cy={padT + plotH - 4} r="3.5" fill="var(--crit)" />
              )}
              {s.internetMs == null && (
                <circle cx={x} cy={padT + 4} r="3.5" fill="var(--crit)" />
              )}
            </g>
          );
        })}

        {/* Подписи оси X */}
        {samples.length > 0 && (
          <>
            <text x={padL} y={height - 6} fill="var(--muted)" fontSize="11" fontFamily="Cascadia Mono, Consolas, monospace">
              {samples[0].timestampLocal}
            </text>
            <text x={width - padR} y={height - 6} textAnchor="end" fill="var(--muted)" fontSize="11" fontFamily="Cascadia Mono, Consolas, monospace">
              {samples[samples.length - 1].timestampLocal} ({tr('мс', 'ms')})
            </text>
          </>
        )}
      </svg>

      <div style={{ display: 'flex', gap: 18, marginTop: 8, fontSize: 12.5, color: 'var(--text-sub)', flexWrap: 'wrap' }}>
        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
          <span style={{ width: 12, height: 3, borderRadius: 2, background: 'var(--ok)', display: 'inline-block' }} />
          {tr('Роутер (Wi-Fi / локалка)', 'Router (Wi-Fi / LAN)')}
        </span>
        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
          <span style={{ width: 12, height: 3, borderRadius: 2, background: 'var(--accent)', display: 'inline-block' }} />
          {tr('Интернет (провайдер / маршрут)', 'Internet (ISP / route)')}
        </span>
        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
          <span style={{ width: 8, height: 8, borderRadius: '50%', background: 'var(--crit)', display: 'inline-block' }} />
          {tr('Потеря пакета', 'Packet loss')}
        </span>
      </div>
    </div>
  );
};
