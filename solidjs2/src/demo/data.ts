/** Mirrors awaex/Settings/Pages/ThemesSettings.awaui (12 built-in theme cards). */
export interface ThemePalette {
  background: string;
  surface: string;
  foreground: string;
  mutedForeground: string;
  primary: string;
  primaryForeground: string;
  border: string;
  input: string;
  ring: string;
  pageBg: string;
  ambientA: string;
  ambientB: string;
}

export interface ThemePreview {
  id: string;
  name: string;
  cardClass: string;
  chipClass: string;
  swatch: string;
  dots: string[];
  dark: boolean;
  palette: ThemePalette;
}

const NeutralDots = ['#ef4444', '#d97706', '#16a34a', '#3b82f6', '#a855f7', '#94a3b8'];
const CreamDots = ['#92400e', '#dc2626', '#65a30d', '#9333ea', '#0e7490', '#fdba74'];
const MintDots = ['#334155', '#ef4444', '#d97706', '#eab308', '#a855f7', '#14b8a6'];
const DarkDots = ['#f87171', '#facc15', '#94a3b8', '#64748b', '#475569', '#5eead4'];
const CoolDots = ['#f87171', '#4ade80', '#22d3ee', '#94a3b8', '#c084fc', '#7dd3fc'];
const WarmDarkDots = ['#fb923c', '#fbbf24', '#facc15', '#f97316', '#f59e0b', '#a8a29e'];

const LightChip = 'rounded-md bg-slate-200 px-2 py-1 font-mono text-xs text-slate-700';
const WarmChip = 'rounded-md bg-amber-100 px-2 py-1 font-mono text-xs text-amber-900';
const MintChip = 'rounded-md bg-teal-100 px-2 py-1 font-mono text-xs text-teal-900';
const DarkChip = 'rounded-md bg-slate-700 px-2 py-1 font-mono text-xs text-slate-100';
const WarmDarkChip = 'rounded-md bg-amber-900 px-2 py-1 font-mono text-xs text-amber-100';

export const LIGHT_THEMES: ThemePreview[] = [
  {
    id: 'default-light', name: 'Default Light', cardClass: 'bg-white text-slate-900', chipClass: LightChip,
    swatch: '#1e293b', dots: NeutralDots, dark: false,
    palette: {
      background: '#ffffff', surface: '#f8fafc', foreground: '#0f172a', mutedForeground: '#64748b',
      primary: '#2563eb', primaryForeground: '#ffffff', border: 'rgba(15,23,42,0.10)', input: 'rgba(15,23,42,0.14)',
      ring: '#3b82f6', pageBg: '#f1f5f9', ambientA: 'rgba(37,99,235,0.10)', ambientB: 'rgba(148,163,184,0.12)',
    },
  },
  {
    id: 'alpine-milk', name: 'Alpine Milk', cardClass: 'bg-slate-50 text-slate-900', chipClass: LightChip,
    swatch: '#3b82f6', dots: NeutralDots, dark: false,
    palette: {
      background: '#f8fafc', surface: '#ffffff', foreground: '#0f172a', mutedForeground: '#64748b',
      primary: '#3b82f6', primaryForeground: '#ffffff', border: 'rgba(15,23,42,0.10)', input: 'rgba(15,23,42,0.14)',
      ring: '#60a5fa', pageBg: '#eef2f7', ambientA: 'rgba(59,130,246,0.12)', ambientB: 'rgba(125,211,252,0.10)',
    },
  },
  {
    id: 'buttercream-diner', name: 'Buttercrem Din…', cardClass: 'bg-amber-50 text-amber-950', chipClass: WarmChip,
    swatch: '#ef4444', dots: CreamDots, dark: false,
    palette: {
      background: '#fffbeb', surface: '#ffffff', foreground: '#451a03', mutedForeground: '#92400e',
      primary: '#ea580c', primaryForeground: '#ffffff', border: 'rgba(146,64,14,0.14)', input: 'rgba(146,64,14,0.18)',
      ring: '#f97316', pageBg: '#fef3c7', ambientA: 'rgba(234,88,12,0.12)', ambientB: 'rgba(239,68,68,0.08)',
    },
  },
  {
    id: 'coastal-linen', name: 'Coastal Linen', cardClass: 'bg-teal-50 text-slate-900', chipClass: LightChip,
    swatch: '#14b8a6', dots: MintDots, dark: false,
    palette: {
      background: '#f0fdfa', surface: '#ffffff', foreground: '#0f172a', mutedForeground: '#0f766e',
      primary: '#0d9488', primaryForeground: '#ffffff', border: 'rgba(15,118,110,0.14)', input: 'rgba(15,118,110,0.18)',
      ring: '#14b8a6', pageBg: '#ccfbf1', ambientA: 'rgba(13,148,136,0.12)', ambientB: 'rgba(56,189,248,0.10)',
    },
  },
  {
    id: 'glacier-mint', name: 'Glacier Mint', cardClass: 'bg-emerald-50 text-slate-900', chipClass: MintChip,
    swatch: '#10b981', dots: MintDots, dark: false,
    palette: {
      background: '#ecfdf5', surface: '#ffffff', foreground: '#064e3b', mutedForeground: '#0f766e',
      primary: '#059669', primaryForeground: '#ffffff', border: 'rgba(6,95,70,0.14)', input: 'rgba(6,95,70,0.18)',
      ring: '#10b981', pageBg: '#d1fae5', ambientA: 'rgba(5,150,105,0.12)', ambientB: 'rgba(52,211,153,0.10)',
    },
  },
  {
    id: 'ivory', name: 'Ivory…', cardClass: 'bg-orange-50 text-slate-900', chipClass: WarmChip,
    swatch: '#f97316', dots: CreamDots, dark: false,
    palette: {
      background: '#fff7ed', surface: '#ffffff', foreground: '#0f172a', mutedForeground: '#78716c',
      primary: '#ea580c', primaryForeground: '#ffffff', border: 'rgba(120,113,108,0.16)', input: 'rgba(120,113,108,0.20)',
      ring: '#fb923c', pageBg: '#ffedd5', ambientA: 'rgba(234,88,12,0.12)', ambientB: 'rgba(251,191,36,0.10)',
    },
  },
];

export const DARK_THEMES: ThemePreview[] = [
  {
    id: 'default-dark', name: 'Default Dark', cardClass: 'bg-slate-900 text-slate-100', chipClass: DarkChip,
    swatch: '#f1f5f9', dots: DarkDots, dark: true,
    palette: {
      background: '#0f172a', surface: '#1a2436', foreground: '#f1f5f9', mutedForeground: '#94a3b8',
      primary: '#2563eb', primaryForeground: '#ffffff', border: 'rgba(148,163,184,0.14)', input: 'rgba(148,163,184,0.18)',
      ring: '#3b82f6', pageBg: '#0b1220', ambientA: 'rgba(37,99,235,0.14)', ambientB: 'rgba(148,163,184,0.08)',
    },
  },
  {
    id: 'midnight', name: 'Midnight', cardClass: 'bg-slate-950 text-slate-100', chipClass: DarkChip,
    swatch: '#2dd4bf', dots: CoolDots, dark: true,
    palette: {
      background: '#0d1420', surface: '#141d2b', foreground: '#e2e8f0', mutedForeground: '#94a3b8',
      primary: '#2563eb', primaryForeground: '#ffffff', border: 'rgba(148,163,184,0.14)', input: 'rgba(148,163,184,0.18)',
      ring: '#3b82f6', pageBg: '#0b111c', ambientA: 'rgba(37,99,235,0.14)', ambientB: 'rgba(45,212,191,0.08)',
    },
  },
  {
    id: 'nord', name: 'Nord', cardClass: 'bg-sky-950 text-slate-100', chipClass: DarkChip,
    swatch: '#38bdf8', dots: CoolDots, dark: true,
    palette: {
      background: '#082f49', surface: '#0f3b57', foreground: '#f0f9ff', mutedForeground: '#93c5fd',
      primary: '#38bdf8', primaryForeground: '#082f49', border: 'rgba(125,211,252,0.16)', input: 'rgba(125,211,252,0.20)',
      ring: '#7dd3fc', pageBg: '#061f31', ambientA: 'rgba(56,189,248,0.14)', ambientB: 'rgba(136,192,208,0.08)',
    },
  },
  {
    id: 'solarized', name: 'Solarized', cardClass: 'bg-amber-950 text-amber-100', chipClass: WarmDarkChip,
    swatch: '#fbbf24', dots: WarmDarkDots, dark: true,
    palette: {
      background: '#451a03', surface: '#5a2408', foreground: '#fef3c7', mutedForeground: '#fcd34d',
      primary: '#f59e0b', primaryForeground: '#451a03', border: 'rgba(251,191,36,0.16)', input: 'rgba(251,191,36,0.20)',
      ring: '#fbbf24', pageBg: '#331403', ambientA: 'rgba(245,158,11,0.14)', ambientB: 'rgba(42,161,152,0.08)',
    },
  },
  {
    id: 'dracula', name: 'Dracula', cardClass: 'bg-purple-950 text-purple-100', chipClass: DarkChip,
    swatch: '#f87171', dots: CoolDots, dark: true,
    palette: {
      background: '#3b0764', surface: '#4c0d80', foreground: '#f3e8ff', mutedForeground: '#d8b4fe',
      primary: '#a855f7', primaryForeground: '#ffffff', border: 'rgba(216,180,254,0.16)', input: 'rgba(216,180,254,0.20)',
      ring: '#c084fc', pageBg: '#2a0449', ambientA: 'rgba(168,85,247,0.16)', ambientB: 'rgba(255,121,198,0.08)',
    },
  },
  {
    id: 'gruvbox', name: 'Gruvbox', cardClass: 'bg-stone-900 text-orange-100', chipClass: WarmDarkChip,
    swatch: '#fb923c', dots: WarmDarkDots, dark: true,
    palette: {
      background: '#292524', surface: '#3a3532', foreground: '#ffedd5', mutedForeground: '#d6d3d1',
      primary: '#f97316', primaryForeground: '#1c1917', border: 'rgba(251,146,60,0.16)', input: 'rgba(251,146,60,0.20)',
      ring: '#fb923c', pageBg: '#1c1917', ambientA: 'rgba(249,115,22,0.14)', ambientB: 'rgba(251,191,36,0.08)',
    },
  },
];

export const ALL_THEMES = [...LIGHT_THEMES, ...DARK_THEMES];

// Public assets are served from Vite's BASE_URL so the site works at both
// the domain root and GitHub Pages project subpaths (/<repo>/).
export const CAPTIONS: Record<string, { src: string; label: string }> = {
  main: { src: `${import.meta.env.BASE_URL}awaex-main.png`, label: '主窗口' },
  settings: { src: `${import.meta.env.BASE_URL}awaex-settings.png`, label: '设置窗口' },
};

/** awaex/InterfaceWindowSettings.awaui + ThemesSettings.awaui */
export const SIDEBAR_PLACEMENTS = [
  { label: 'Right', detail: '侧栏在右 · 默认', active: true },
  { label: 'Left', detail: '侧栏在左', active: false },
  { label: 'Top', detail: '折叠侧栏 · 标签在顶部', active: false },
  { label: 'Bottom', detail: '折叠侧栏 · 标签在底部', active: false },
];

export const WINDOW_BACKDROPS = [
  { label: 'Acrylic', active: true },
  { label: 'Mica', active: false },
  { label: 'None', active: false },
  { label: 'Solid', active: false },
];

export const APPEARANCE_SWITCHES = [
  'Auto / Light / Dark',
  'Use System Accent Color',
  'Adaptive Color Palette',
  'Use Transparent Background',
  'Tint With Theme',
  'Background Opacity 0.70',
];
