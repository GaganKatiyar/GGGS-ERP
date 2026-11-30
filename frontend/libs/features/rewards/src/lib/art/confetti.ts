/** Confetti for the moments a medal lands: a canvas over the page, removed when the last piece falls. */
interface Piece {
  x: number;
  y: number;
  vx: number;
  vy: number;
  w: number;
  h: number;
  r: number;
  vr: number;
  c: string;
  round: boolean;
  t: number;
}

const COLOURS = ['#f2b636', '#ffd765', '#df2d2d', '#ef6b4f', '#ffffff', '#6c83a6', '#fff5cc', '#c0773c'];
let canvas: HTMLCanvasElement | null = null;
let pieces: Piece[] = [];
let frame = 0;

/** Bursts confetti from a point on screen; `power` scales the spread. Nothing happens when the person prefers less motion. */
export function burst(x: number, y: number, count = 100, power = 1): void {
  if (typeof window === 'undefined' || window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
    return;
  }

  for (let i = 0; i < count; i++) {
    const angle = Math.random() * Math.PI * 2;
    const speed = (Math.random() * 9 + 4) * power;
    pieces.push({ x, y, vx: Math.cos(angle) * speed, vy: Math.sin(angle) * speed - 6 * power, w: 5 + Math.random() * 7, h: 7 + Math.random() * 9, r: Math.random() * 6, vr: (Math.random() - 0.5) * 0.35, c: COLOURS[i % COLOURS.length], round: Math.random() < 0.25, t: 0 });
  }

  if (!frame) {
    frame = requestAnimationFrame(draw);
  }
}

/** Confetti from the middle of an element. */
export function burstFrom(element: Element | null | undefined, count = 100, power = 1): void {
  if (element) {
    const box = element.getBoundingClientRect();
    burst(box.left + box.width / 2, box.top + box.height / 2, count, power);
  }
}

function draw(): void {
  if (!canvas) {
    canvas = document.createElement('canvas');
    canvas.setAttribute('aria-hidden', 'true');
    canvas.style.cssText = 'position:fixed;inset:0;width:100%;height:100%;pointer-events:none;z-index:2000';
    document.body.append(canvas);
  }

  const ratio = window.devicePixelRatio || 1;
  if (canvas.width !== innerWidth * ratio) {
    canvas.width = innerWidth * ratio;
    canvas.height = innerHeight * ratio;
  }

  const context = canvas.getContext('2d');
  if (!context) {
    return;
  }

  context.setTransform(ratio, 0, 0, ratio, 0, 0);
  context.clearRect(0, 0, innerWidth, innerHeight);
  for (const p of pieces) {
    p.vy += 0.28;
    p.vx *= 0.985;
    p.vy *= 0.985;
    p.x += p.vx;
    p.y += p.vy;
    p.r += p.vr;
    p.t++;
    context.save();
    context.translate(p.x, p.y);
    context.rotate(p.r);
    context.globalAlpha = Math.max(0, 1 - p.t / 170);
    context.fillStyle = p.c;
    if (p.round) {
      context.beginPath();
      context.arc(0, 0, p.w / 2, 0, 7);
      context.fill();
    } else {
      context.scale(1, Math.cos(p.t * 0.15));
      context.fillRect(-p.w / 2, -p.h / 2, p.w, p.h);
    }
    context.restore();
  }

  pieces = pieces.filter((p) => p.t < 170 && p.y < innerHeight + 40);
  if (pieces.length) {
    frame = requestAnimationFrame(draw);
  } else {
    frame = 0;
    canvas.remove();
    canvas = null;
  }
}
