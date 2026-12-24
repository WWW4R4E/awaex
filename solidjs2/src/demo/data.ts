/** Mirrors awaex settings catalogs (Base16Schemes.cs, ThemesSettings.awaui, InterfaceWindowSettings.awaui). */
export { ALL_THEMES, DARK_THEMES, LIGHT_THEMES, type ThemePalette, type ThemePreview } from './themes';

export const APPEARANCES = ['Auto', 'Light', 'Dark'] as const;
export type Appearance = (typeof APPEARANCES)[number];

// Public assets are served from Vite's BASE_URL so the site works at both
// the domain root and GitHub Pages project subpaths (/<repo>/).
export const CAPTIONS: Record<string, { src: string; label: string }> = {
  main: { src: `${import.meta.env.BASE_URL}awaex-main.png`, label: '主窗口' },
  settings: { src: `${import.meta.env.BASE_URL}awaex-settings.png`, label: '设置窗口' },
};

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
  'Use System Accent Color',
  'Custom Accent Color (Dark / Light)',
  'Adaptive Color Palette',
  'Use Transparent Background',
  'Tint With Theme',
  'Background Opacity 0.70',
];
