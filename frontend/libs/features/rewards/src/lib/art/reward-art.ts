import { Directive, ElementRef, effect, inject, input } from '@angular/core';
import type { MedalEmblem, MedalTier, RecognitionItem, RecognitionLook, TrophyMetal, TrophyStyle } from '@gggs/shared/models';

/**
 * Medals and trophies drawn as SVG: metal gradients, a bevel light, laurel leaves, faceted stars.
 * Everything drawn comes from the enums of a recognition type's look; the only free text (the name
 * engraved on a medal's back) goes through {@link engraving}, which keeps letters, digits and spaces.
 */
type Palette = readonly [string, string, string, string, string];

const METALS: Record<string, Palette> = {
  gold: ['#6e4504', '#b07a0e', '#e3a82c', '#ffd765', '#fff5cc'],
  silver: ['#4a515c', '#858d99', '#bfc5ce', '#e6eaef', '#ffffff'],
  bronze: ['#4e250f', '#8a4a20', '#c0773c', '#eeac77', '#ffe1c6'],
  platinum: ['#34445f', '#6c83a6', '#adc1de', '#e0ebfa', '#ffffff'],
  rose: ['#69291c', '#a95a44', '#d8917b', '#f6c4b3', '#fff0ea'],
  blueglass: ['#1c4a86', '#4f88cf', '#9cc4f1', '#d6e9fd', '#ffffff'],
  roseglass: ['#7d2443', '#c9617f', '#efa7bb', '#fcdbe4', '#ffffff'],
};

const RIBBONS: Record<MedalTier, readonly [string, string, string]> = {
  Platinum: ['#1d3b78', '#ffffff', '#4f78c4'],
  Gold: ['#bd141b', '#fff6e0', '#efb12f'],
  Silver: ['#8a1016', '#ffffff', '#c9282e'],
  Bronze: ['#5e1712', '#f6e4cf', '#b45a2a'],
};

const EMBLEM_PATH: Partial<Record<MedalEmblem, string>> = {
  Heart: 'M0 26C-34 4-33-24-13-25.5-4-26.3 0-18 0-14.5 0-18 4-26.3 13-25.5 33-24 34 4 0 26Z',
  Bolt: 'M7-31L-19 4H-3L-9 31 19-5H3Z',
};

let uidCounter = 0;
const uid = (prefix: string) => prefix + ++uidCounter;
const f2 = (n: number) => n.toFixed(2);
const hex = (h: string) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16));
const mix = (a: string, b: string, t: number) => {
  const from = hex(a);
  const to = hex(b);
  return '#' + from.map((v, i) => Math.round(v + (to[i] - v) * t).toString(16).padStart(2, '0')).join('');
};
const shade = (p: Palette, t: number) => {
  const x = Math.max(0, Math.min(1, t)) * 4;
  const i = Math.min(3, Math.floor(x));
  return mix(p[i], p[i + 1], x - i);
};
const stops = (list: readonly (readonly [number, string, number?])[]) =>
  list.map(([o, c, op]) => `<stop offset="${o}" stop-color="${c}"${op !== undefined ? ` stop-opacity="${op}"` : ''}/>`).join('');
const metalStops = (p: Palette) => stops([[0, p[3]], [0.16, p[4]], [0.34, p[2]], [0.52, p[1]], [0.7, p[3]], [0.86, p[2]], [1, p[0]]]);
const cylStops = (p: Palette) => stops([[0, p[0]], [0.1, p[1]], [0.27, p[3]], [0.37, p[4]], [0.47, p[3]], [0.66, p[2]], [0.86, p[1]], [1, p[0]]]);
const bevel = (id: string) =>
  `<filter id="${id}" x="-20%" y="-20%" width="140%" height="140%"><feGaussianBlur in="SourceAlpha" stdDeviation="1.4" result="b"/><feSpecularLighting in="b" surfaceScale="3" specularConstant="1.05" specularExponent="16" lighting-color="#fff" result="s"><feDistantLight azimuth="225" elevation="40"/></feSpecularLighting><feComposite in="s" in2="SourceAlpha" operator="in" result="s2"/><feComposite in="SourceGraphic" in2="s2" operator="arithmetic" k1="0" k2="1" k3=".8" k4="0"/></filter>`;

function starPoints(cx: number, cy: number, outer: number, inner: number): [number, number][] {
  const points: [number, number][] = [];
  for (let i = 0; i < 10; i++) {
    const a = ((-90 + i * 36) * Math.PI) / 180;
    const d = i % 2 ? inner : outer;
    points.push([cx + d * Math.cos(a), cy + d * Math.sin(a)]);
  }
  return points;
}

/** A polygon cut into triangles from its centre, each lit by its angle to the light: a faceted gem. */
function facets(cx: number, cy: number, points: readonly [number, number][], pal: Palette, opacity = 1): string {
  let out = '';
  for (let i = 0; i < points.length; i++) {
    const a = points[i];
    const b = points[(i + 1) % points.length];
    let nx = b[1] - a[1];
    let ny = -(b[0] - a[0]);
    if (nx * ((a[0] + b[0]) / 2 - cx) + ny * ((a[1] + b[1]) / 2 - cy) < 0) {
      nx = -nx;
      ny = -ny;
    }
    const lit = (nx * -0.55 + ny * -0.83) / (Math.hypot(nx, ny) || 1);
    const c = shade(pal, 0.1 + 0.88 * (0.5 + 0.5 * lit));
    const fade = opacity < 1 ? ` fill-opacity="${opacity}" stroke-opacity="${opacity}"` : '';
    out += `<path d="M${f2(cx)} ${f2(cy)}L${f2(a[0])} ${f2(a[1])}L${f2(b[0])} ${f2(b[1])}Z" fill="${c}" stroke="${c}" stroke-width=".5" stroke-linejoin="round"${fade}/>`;
  }
  return out;
}

function emblem(id: string, kind: MedalEmblem, pal: Palette, cx: number, cy: number, scale = 1): string {
  const path = EMBLEM_PATH[kind];
  if (!path) {
    return `<g filter="url(#${id}bf)">${facets(cx, cy, starPoints(cx, cy, 31 * scale, 13 * scale), pal)}</g>`;
  }
  const t = `translate(${cx} ${cy}) scale(${scale})`;
  return `<defs><linearGradient id="${id}em" x1="0" y1="0" x2="1" y2="1">${stops([[0, pal[4]], [0.35, pal[3]], [0.7, pal[2]], [1, pal[1]]])}</linearGradient><clipPath id="${id}half"><rect x="0" y="-40" width="40" height="80"/></clipPath></defs><g filter="url(#${id}bf)"><path d="${path}" transform="${t}" fill="url(#${id}em)"/><path d="${path}" transform="${t}" fill="${pal[0]}" opacity=".2" clip-path="url(#${id}half)"/></g>`;
}

/** Text engraved into the metal: letters, digits, spaces and a few marks, nothing that is markup. */
export function engraving(text: string): string {
  return text.replace(/&/g, 'and').replace(/[^\p{L}\p{N} .,'-]/gu, '').slice(0, 40);
}

export interface MedalOptions {
  readonly tier: MedalTier;
  readonly emblem: MedalEmblem;
  /** The ribbon above the medal; off for a bare coin. */
  readonly ribbon?: boolean;
  /** Only the emblem on the face: for small sizes. */
  readonly mini?: boolean;
  /** The engraved back: who it was awarded to, for what, when. */
  readonly back?: { readonly name: string; readonly label: string; readonly date: string; readonly company: string };
  readonly shine?: boolean;
}

export function medalSvg(o: MedalOptions): string {
  const pal = METALS[o.tier.toLowerCase()];
  const rb = RIBBONS[o.tier];
  const ribbon = o.ribbon !== false;
  const id = uid('m');
  const cy = ribbon ? 200 : 100;
  const vb = ribbon ? '0 0 200 286' : '16 16 168 168';
  const ry = cy - 62;
  let defs = `<linearGradient id="${id}rim" x1="0" y1="0" x2="1" y2="1">${metalStops(pal)}</linearGradient><linearGradient id="${id}bev" x1="0" y1="0" x2="1" y2="1">${stops([[0, pal[1]], [0.5, pal[2]], [1, pal[4]]])}</linearGradient><radialGradient id="${id}face" cx=".38" cy=".3" r=".85">${stops([[0, pal[4]], [0.28, pal[3]], [0.7, pal[2]], [1, pal[1]]])}</radialGradient><linearGradient id="${id}lf" x1="0" y1="0" x2="1" y2="1">${stops([[0, pal[4]], [0.5, pal[3]], [1, pal[1]]])}</linearGradient><linearGradient id="${id}sh" x1="0" x2="1">${stops([[0, '#fff', 0], [0.5, '#fff', 0.8], [1, '#fff', 0]])}</linearGradient><clipPath id="${id}clip"><circle cx="100" cy="${cy}" r="80"/></clipPath>${bevel(id + 'bf')}<filter id="${id}bl" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="6"/></filter>`;
  let rib = '';
  if (ribbon) {
    defs += `<clipPath id="${id}rc"><path d="M52 0H148V${ry}L100 ${ry + 26}L52 ${ry}Z"/></clipPath><linearGradient id="${id}fold" x1="0" x2="1">${stops([[0, '#000', 0.3], [0.18, '#000', 0], [0.38, '#fff', 0.22], [0.55, '#fff', 0], [0.8, '#000', 0.1], [1, '#000', 0.34]])}</linearGradient><linearGradient id="${id}fv" x1="0" y1="0" x2="0" y2="1">${stops([[0, '#000', 0.28], [0.14, '#000', 0], [0.8, '#000', 0], [1, '#000', 0.3]])}</linearGradient>`;
    const h = ry + 30;
    rib = `<g clip-path="url(#${id}rc)"><rect x="52" width="96" height="${h}" fill="${rb[0]}"/><rect x="66" width="68" height="${h}" fill="${rb[1]}"/><rect x="72" width="56" height="${h}" fill="${rb[2]}"/><rect x="95" width="10" height="${h}" fill="${rb[1]}" opacity=".9"/><rect x="52" width="96" height="${h}" fill="url(#${id}fold)"/><rect x="52" width="96" height="${h}" fill="url(#${id}fv)"/></g><rect x="46" y="30" width="108" height="17" rx="4.5" fill="url(#${id}rim)"/><rect x="51" y="32.5" width="98" height="3" rx="1.5" fill="#fff" opacity=".6"/><circle cx="57" cy="38.5" r="2.6" fill="${pal[1]}"/><circle cx="143" cy="38.5" r="2.6" fill="${pal[1]}"/>`;
  }

  let inner: string;
  if (o.back) {
    const line = (y: number, text: string, size: number, weight: number, spacing: number, serif = false) => {
      const family = serif ? 'Fraunces, Georgia, serif' : 'Manrope, sans-serif';
      return `<text x="100" y="${y + 0.8}" text-anchor="middle" font-family="${family}" font-size="${size}" font-weight="${weight}" letter-spacing="${spacing}" fill="${pal[4]}" fill-opacity=".7">${text}</text><text x="100" y="${y}" text-anchor="middle" font-family="${family}" font-size="${size}" font-weight="${weight}" letter-spacing="${spacing}" fill="${pal[0]}" fill-opacity=".62">${text}</text>`;
    };
    const name = engraving(o.back.name);
    inner =
      `<circle cx="100" cy="${cy}" r="58" fill="none" stroke="${pal[1]}" stroke-opacity=".5" stroke-width=".8"/>` +
      line(cy - 30, 'AWARDED TO', 6.5, 800, 2.4) +
      line(cy - 6, name, name.length > 13 ? 14 : 16.5, 600, 0, true) +
      `<line x1="74" x2="126" y1="${cy + 5}" y2="${cy + 5}" stroke="${pal[1]}" stroke-opacity=".6"/>` +
      line(cy + 19, engraving(o.back.label).toUpperCase(), 5.6, 800, 1.3) +
      line(cy + 31, engraving(o.back.date).toUpperCase(), 5.6, 700, 1.5) +
      line(cy + 46, engraving(o.back.company).toUpperCase(), 5.5, 800, 2);
  } else if (!o.mini) {
    let rays = '';
    for (let i = 0; i < 60; i++) {
      const a = (i * 6 * Math.PI) / 180;
      rays += `<line x1="${f2(100 + 22 * Math.cos(a))}" y1="${f2(cy + 22 * Math.sin(a))}" x2="${f2(100 + 66 * Math.cos(a))}" y2="${f2(cy + 66 * Math.sin(a))}" stroke="${i % 2 ? pal[0] : pal[4]}" stroke-opacity="${i % 2 ? 0.07 : 0.2}" stroke-width=".7"/>`;
    }
    let leaves = '';
    for (const side of [-1, 1]) {
      for (let k = 0; k < 6; k++) {
        const angle = 90 + side * (22 + k * 12);
        const ar = (angle * Math.PI) / 180;
        for (const [radius, twist] of [[50.5, -1], [57.5, 1]]) {
          const x = 100 + radius * Math.cos(ar);
          const y = cy + radius * Math.sin(ar);
          leaves += `<ellipse cx="${f2(x)}" cy="${f2(y)}" rx="6.2" ry="2.6" transform="rotate(${f2(angle + 90 + twist * side * 28)} ${f2(x)} ${f2(y)})" fill="url(#${id}lf)"/>`;
        }
      }
    }
    const label = `${o.tier.toUpperCase()} STAR MEDAL`;
    defs += `<path id="${id}arc" d="M46 ${cy}A54 54 0 0 1 154 ${cy}"/>`;
    inner = `${rays}<circle cx="100" cy="${cy}" r="61" fill="none" stroke="${pal[1]}" stroke-opacity=".45" stroke-width=".8"/><text font-family="Manrope, sans-serif" font-size="8" font-weight="800" letter-spacing="2" fill="${pal[4]}" fill-opacity=".75" dy=".8"><textPath href="#${id}arc" startOffset="50%" text-anchor="middle">${label}</textPath></text><text font-family="Manrope, sans-serif" font-size="8" font-weight="800" letter-spacing="2" fill="${pal[0]}" fill-opacity=".55"><textPath href="#${id}arc" startOffset="50%" text-anchor="middle">${label}</textPath></text><g filter="url(#${id}bf)">${leaves}</g><circle cx="100" cy="${cy}" r="40" fill="none" stroke="${pal[1]}" stroke-opacity=".45" stroke-width=".9"/>${emblem(id, o.emblem, pal, 100, cy + 1)}`;
  } else {
    inner = emblem(id, o.emblem, pal, 100, cy + 1, 1.25);
  }

  const shine = o.shine === false ? '' : `<rect class="sr-shine" x="-40" y="${cy - 100}" width="34" height="200" fill="url(#${id}sh)" style="animation-delay:${(Math.random() * 4).toFixed(2)}s"/>`;
  return `<svg class="sr-medal" viewBox="${vb}" xmlns="http://www.w3.org/2000/svg" aria-hidden="true"><defs>${defs}</defs>${rib}<circle cx="100" cy="${cy}" r="80" fill="url(#${id}rim)"/><circle cx="100" cy="${cy}" r="79.2" fill="none" stroke="${pal[4]}" stroke-opacity=".55" stroke-width="1.3"/><circle cx="100" cy="${cy}" r="76" fill="none" stroke="${pal[1]}" stroke-width="4" stroke-dasharray="1.1 1.5" opacity=".5"/><circle cx="100" cy="${cy}" r="71.5" fill="url(#${id}bev)"/><circle cx="100" cy="${cy}" r="67" fill="url(#${id}face)"/>${inner}<g clip-path="url(#${id}clip)"><ellipse cx="66" cy="${cy - 44}" rx="48" ry="19" transform="rotate(-38 66 ${cy - 44})" fill="#fff" opacity=".42" filter="url(#${id}bl)"/>${shine}</g></svg>`;
}

export interface TrophyOptions {
  readonly style: TrophyStyle;
  readonly metal: TrophyMetal;
  /** The plate on the plinth, usually the year. */
  readonly plate?: string;
}

export function trophySvg(o: TrophyOptions): string {
  const pal = METALS[o.metal.toLowerCase()];
  const gold = METALS['gold'];
  const id = uid('t');
  const plate = engraving(o.plate ?? '').toUpperCase();
  const fs = plate.length > 8 ? 6.2 : 8;
  const defs = `<linearGradient id="${id}cyl" x1="0" x2="1">${cylStops(pal)}</linearGradient><linearGradient id="${id}cv" x1="0" y1="0" x2="1" y2="1">${stops([[0, pal[4]], [0.4, pal[2]], [1, pal[0]]])}</linearGradient><linearGradient id="${id}rim" x1="0" y1="0" x2="0" y2="1">${stops([[0, pal[4]], [1, pal[2]]])}</linearGradient><linearGradient id="${id}in" x1="0" y1="0" x2="0" y2="1">${stops([[0, pal[0]], [0.6, pal[1]], [1, pal[2]]])}</linearGradient><linearGradient id="${id}dk" x1="0" y1="0" x2="0" y2="1">${stops([[0, '#000', 0], [0.65, '#000', 0], [1, '#000', 0.22]])}</linearGradient><radialGradient id="${id}face" cx=".38" cy=".3" r=".85">${stops([[0, pal[4]], [0.28, pal[3]], [0.7, pal[2]], [1, pal[1]]])}</radialGradient><radialGradient id="${id}sph" cx=".35" cy=".3" r=".75">${stops([[0, pal[4]], [0.3, pal[3]], [0.7, pal[2]], [1, pal[0]]])}</radialGradient><linearGradient id="${id}mt" x1="0" y1="0" x2="1" y2="1">${metalStops(pal)}</linearGradient><linearGradient id="${id}lf" x1="0" y1="0" x2="1" y2="1">${stops([[0, pal[4]], [0.5, pal[3]], [1, pal[1]]])}</linearGradient><linearGradient id="${id}pl" x1="0" y1="0" x2="1" y2="1">${metalStops(gold)}</linearGradient><linearGradient id="${id}bs" x1="0" y1="0" x2="0" y2="1">${stops([[0, '#54444a'], [1, '#241c20']])}</linearGradient><linearGradient id="${id}bs2" x1="0" y1="0" x2="0" y2="1">${stops([[0, '#66555b'], [1, '#33282c']])}</linearGradient><linearGradient id="${id}sh" x1="0" x2="1">${stops([[0, '#fff', 0], [0.5, '#fff', 0.75], [1, '#fff', 0]])}</linearGradient>${bevel(id + 'bf')}<filter id="${id}b1"><feGaussianBlur stdDeviation="1.3"/></filter>`;
  const base = `<rect x="34" y="246" width="132" height="42" rx="6" fill="url(#${id}bs)"/><rect x="37" y="247" width="126" height="2" rx="1" fill="#fff" opacity=".2"/><rect x="46" y="228" width="108" height="20" rx="4" fill="url(#${id}bs2)"/><rect x="64" y="256" width="72" height="22" rx="3" fill="url(#${id}pl)"/><text x="100" y="${270.2 - (8 - fs) / 2}" text-anchor="middle" font-family="Manrope, sans-serif" font-weight="800" font-size="${fs}" letter-spacing="1.4" fill="#5a3803" fill-opacity=".8">${plate}</text>`;
  const foot = (top: number) =>
    `<rect x="62" y="216" width="76" height="9" fill="url(#${id}cyl)"/><ellipse cx="100" cy="225" rx="38" ry="5" fill="url(#${id}cyl)"/><ellipse cx="100" cy="216" rx="38" ry="6.5" fill="url(#${id}rim)"/><path d="M86 216C91 ${top + 30} 92 ${top + 16} 93.5 ${top}L106.5 ${top}C108 ${top + 16} 109 ${top + 30} 114 216Z" fill="url(#${id}cyl)"/><ellipse cx="100" cy="${(top + 216) / 2 + 4}" rx="13" ry="6" fill="url(#${id}cyl)"/><ellipse cx="100" cy="${top}" rx="17" ry="4.6" fill="url(#${id}cyl)"/>`;
  let body: string;
  if (o.style === 'Cup') {
    body =
      foot(176) +
      `<path d="M44 66C6 62 4 120 56 130" fill="none" stroke="url(#${id}cv)" stroke-width="10" stroke-linecap="round"/><path d="M156 66C194 62 196 120 144 130" fill="none" stroke="url(#${id}cv)" stroke-width="10" stroke-linecap="round"/><path d="M36 50C36 122 62 170 100 174C138 170 164 122 164 50Z" fill="url(#${id}cyl)"/><path d="M36 50C36 122 62 170 100 174C138 170 164 122 164 50Z" fill="url(#${id}dk)"/><path d="M38 76C70 85 130 85 162 76" fill="none" stroke="${pal[1]}" stroke-opacity=".55" stroke-width="1.2"/><circle cx="100" cy="116" r="27" fill="url(#${id}face)" stroke="${pal[1]}" stroke-opacity=".6"/><g filter="url(#${id}bf)">${facets(100, 116, starPoints(100, 116, 19, 8), pal)}</g><ellipse cx="100" cy="50" rx="64" ry="11" fill="url(#${id}rim)"/><ellipse cx="100" cy="51.5" rx="58" ry="8" fill="url(#${id}in)"/><path d="M52 62C52 112 64 144 84 162C68 136 60 104 60 62Z" fill="#fff" opacity=".55" filter="url(#${id}b1)"/><rect class="sr-shine" x="-40" y="40" width="30" height="140" fill="url(#${id}sh)" opacity=".7" style="animation-delay:${(Math.random() * 4).toFixed(2)}s"/>`;
  } else if (o.style === 'Star') {
    body = `<rect x="62" y="216" width="76" height="9" fill="url(#${id}cyl)"/><ellipse cx="100" cy="225" rx="38" ry="5" fill="url(#${id}cyl)"/><ellipse cx="100" cy="216" rx="38" ry="6.5" fill="url(#${id}rim)"/><rect x="89" y="150" width="22" height="66" fill="url(#${id}cyl)"/><ellipse cx="100" cy="212" rx="18" ry="5" fill="url(#${id}cyl)"/><ellipse cx="100" cy="186" rx="14" ry="4.5" fill="url(#${id}cyl)"/><ellipse cx="100" cy="153" rx="17" ry="5" fill="url(#${id}cyl)"/><circle cx="100" cy="138" r="16" fill="url(#${id}sph)"/><g filter="url(#${id}bf)">${facets(100, 82, starPoints(100, 82, 66, 27), pal)}</g><circle cx="74" cy="44" r="3" fill="#fff" filter="url(#${id}b1)"/>`;
  } else if (o.style === 'Crystal') {
    const points: [number, number][] = [[100, 22], [140, 66], [136, 170], [124, 229], [76, 229], [64, 170], [60, 66]];
    body = `<ellipse cx="100" cy="231" rx="44" ry="6" fill="${pal[3]}" opacity=".9" filter="url(#${id}b1)"/>${facets(100, 118, points, pal, 0.86)}${points.map((p) => `<line x1="100" y1="118" x2="${p[0]}" y2="${p[1]}" stroke="#fff" stroke-opacity=".55" stroke-width=".8"/>`).join('')}<path d="${points.map((p, i) => (i ? 'L' : 'M') + p[0] + ' ' + p[1]).join('')}Z" fill="none" stroke="#fff" stroke-opacity=".85" stroke-width="1.4" stroke-linejoin="round"/><path d="${starPoints(100, 112, 20, 8.5).map((p, i) => (i ? 'L' : 'M') + f2(p[0]) + ' ' + f2(p[1])).join('')}Z" fill="#fff" fill-opacity=".28" stroke="#fff" stroke-opacity=".8"/><path d="M70 72L82 66L80 186L71 196Z" fill="#fff" opacity=".5" filter="url(#${id}b1)"/>`;
  } else {
    let leaves = '';
    for (const side of [-1, 1]) {
      for (let k = 0; k < 9; k++) {
        const angle = 90 + side * (28 + k * 15.5);
        const ar = (angle * Math.PI) / 180;
        for (const [radius, twist] of [[54, -1], [64, 1]]) {
          const x = 100 + radius * Math.cos(ar);
          const y = 100 + radius * Math.sin(ar);
          leaves += `<ellipse cx="${f2(x)}" cy="${f2(y)}" rx="10.5" ry="4.2" transform="rotate(${f2(angle + 90 + twist * side * 30)} ${f2(x)} ${f2(y)})" fill="url(#${id}lf)"/>`;
        }
      }
    }
    body = foot(160) + `<path d="M86 150L74 172L90 166L100 176L110 166L126 172L114 150Z" fill="#c41c22"/><g filter="url(#${id}bf)">${leaves}</g><circle cx="100" cy="100" r="44" fill="url(#${id}mt)"/><circle cx="100" cy="100" r="39" fill="url(#${id}face)"/><g filter="url(#${id}bf)">${facets(100, 101, starPoints(100, 101, 25, 10.5), pal)}</g><ellipse cx="82" cy="78" rx="18" ry="8" transform="rotate(-35 82 78)" fill="#fff" opacity=".45" filter="url(#${id}b1)"/>`;
  }
  return `<svg class="sr-trophy" viewBox="0 0 200 300" xmlns="http://www.w3.org/2000/svg" aria-hidden="true"><defs>${defs}</defs>${base}${body}</svg>`;
}

/** A medal as a coin with depth: a stack of edge discs between an embossed front and an engraved back. */
export function coinHtml(tier: MedalTier, emblemKind: MedalEmblem, back: MedalOptions['back']): string {
  const pal = METALS[tier.toLowerCase()];
  let edges = '';
  for (let z = -5; z <= 5; z++) {
    edges += `<i class="sr-edge" style="transform:translateZ(${z}px);background:radial-gradient(circle,${pal[1]},${z % 2 ? pal[0] : pal[2]})"></i>`;
  }
  return `<div class="sr-coin">${edges}<div class="sr-face sr-face--front">${medalSvg({ tier, emblem: emblemKind, ribbon: false })}</div><div class="sr-face sr-face--back">${medalSvg({ tier, emblem: emblemKind, ribbon: false, back, shine: false })}</div></div>`;
}

/** The medal or trophy for a recognition: trophies for awards, medals for the rest. */
export function artFor(item: Pick<RecognitionItem, 'kind' | 'givenOn'> & { readonly look?: RecognitionLook }, options: { readonly ribbon?: boolean; readonly mini?: boolean; readonly shine?: boolean } = {}): string {
  const look = item.look ?? DEFAULT_LOOK;
  return item.kind === 'Award'
    ? trophySvg({ style: look.trophy, metal: look.metal, plate: item.givenOn.slice(0, 4) })
    : medalSvg({ tier: look.tier, emblem: look.emblem, ribbon: options.ribbon, mini: options.mini, shine: options.shine });
}

export const DEFAULT_LOOK: RecognitionLook = { tier: 'Silver', emblem: 'Star', trophy: 'Cup', metal: 'Gold', period: 'Anytime' };

/**
 * Puts drawn markup (from the functions above) into the host element. It is parsed as an inert
 * document and its nodes adopted, so nothing in it runs; the markup carries no outside text but the
 * engraving, which {@link engraving} strips to plain letters.
 */
@Directive({ selector: '[gggsRewardArt]' })
export class RewardArt {
  readonly gggsRewardArt = input.required<string>();

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    effect(() => {
      const parsed = new DOMParser().parseFromString(`<body>${this.gggsRewardArt()}</body>`, 'text/html');
      host.replaceChildren(...Array.from(parsed.body.childNodes, (node) => document.importNode(node, true)));
    });
  }
}
