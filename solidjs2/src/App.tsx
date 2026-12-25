import { createEffect, createMemo, createSignal, For, onSettled, Show } from 'solid-js';
import { toast } from 'solid-sonner';
import { Badge } from '~/components/ui/badge';
import { Button } from '~/components/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '~/components/ui/card';
import { Separator } from '~/components/ui/separator';
import { Toaster } from '~/components/ui/sonner';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '~/components/ui/tabs';
import './App.css';
import {
  ALL_THEMES,
  APPEARANCE_SWITCHES,
  APPEARANCES,
  CAPTIONS,
  DARK_THEMES,
  LIGHT_THEMES,
  SIDEBAR_PLACEMENTS,
  WINDOW_BACKDROPS,
  type Appearance,
  type ThemePreview,
} from './demo/data';
import { Icon } from './demo/icons';
import { foregroundForHex } from './demo/themes';

// Click areas centered on the icons in the full-window screenshots in public/.
const SHOT_HOTSPOTS = {
  // Gear icon center: (75.8%, 96.8%) in awaex-main.png.
  openSettings: { left: '73.8%', top: '93.8%', width: '4%', height: '6%' },
  // Bounds of the settings window in awaex-settings.png; clicks outside dismiss it.
  settingsWindow: { left: '5.1%', top: '1.7%', width: '89.7%', height: '96.8%' },
  // Close (×) icon center: (91.5%, 5.3%) in awaex-settings.png.
  closeSettings: { left: '89.5%', top: '2.3%', width: '4%', height: '6%' },
};

function ThemeCard(props: { theme: ThemePreview; selected: boolean; onSelect: (id: string) => void }) {
  return (
    <button
      type="button"
      class={['awaex-set-theme-card', { 'awaex-set-theme-card-active': props.selected }]}
      title={props.theme.name}
      onClick={() => props.onSelect(props.theme.id)}
    >
      <div class="awaex-set-theme-preview" style={props.theme.cardStyle}>
        <div class="awaex-set-theme-preview-head">
          <span class="awaex-set-theme-aa">Aa</span>
          <div class="awaex-set-theme-preview-actions">
            <span class="awaex-set-theme-chip" style={props.theme.chipStyle}>~/</span>
            <span class="awaex-set-theme-swatch" style={{ 'background-color': props.theme.swatch }} />
          </div>
        </div>
        <div class="awaex-set-theme-dots">
          <For each={props.theme.dots}>
            {(dot) => <span class="awaex-set-theme-dot" style={{ 'background-color': dot }} />}
          </For>
        </div>
      </div>
      <span class="awaex-set-theme-name">{props.theme.name}</span>
    </button>
  );
}

export default function App() {
  const [captionKey, setCaptionKey] = createSignal<keyof typeof CAPTIONS>('main');
  const [appearance, setAppearance] = createSignal<Appearance>('Auto');
  const [systemDark, setSystemDark] = createSignal(false);
  const [lightTheme, setLightTheme] = createSignal('default-light');
  const [darkTheme, setDarkTheme] = createSignal('default-dark');
  const [accentOverride, setAccentOverride] = createSignal('Auto');

  const caption = () => CAPTIONS[captionKey()];
  const resolvedDark = createMemo(
    () => appearance() === 'Dark' || (appearance() === 'Auto' && systemDark()),
  );
  const activeTheme = createMemo(() => {
    const dark = resolvedDark();
    const list = dark ? DARK_THEMES : LIGHT_THEMES;
    return list.find((t) => t.id === (dark ? darkTheme() : lightTheme())) ?? list[0];
  });
  const currentAccent = createMemo(() =>
    /^#[0-9a-fA-F]{6}$/.test(accentOverride()) ? accentOverride() : activeTheme().palette.primary,
  );

  // Auto follows the OS preference, like ThemePalette.ForMode / CommonSettings.ResolveDark.
  onSettled(() => {
    if (typeof window === 'undefined' || !window.matchMedia) return;
    const media = window.matchMedia('(prefers-color-scheme: dark)');
    setSystemDark(media.matches);
    const onChange = (event: MediaQueryListEvent) => setSystemDark(event.matches);
    media.addEventListener('change', onChange);
    return () => media.removeEventListener('change', onChange);
  });

  createEffect(
    () => activeTheme(),
    (theme) => {
      const p = theme.palette;
      const root = document.documentElement;
      root.classList.toggle('dark', theme.dark);
      root.dataset.awaexThemeId = theme.id;
      const vars: Record<string, string> = {
        '--background': p.background,
        '--foreground': p.foreground,
        '--card': p.surface,
        '--card-foreground': p.foreground,
        '--popover': p.surface,
        '--popover-foreground': p.foreground,
        '--secondary': p.surface,
        '--secondary-foreground': p.foreground,
        '--muted': p.surface,
        '--muted-foreground': p.mutedForeground,
        '--accent': p.border,
        '--accent-foreground': p.foreground,
        '--border': p.border,
        '--input': p.input,
        '--ring': p.ring,
        '--awaex-accent': p.primary,
        '--awaex-page-bg': p.pageBg,
        '--awaex-ambient-a': p.ambientA,
        '--awaex-ambient-b': p.ambientB,
      };
      for (const [key, value] of Object.entries(vars)) root.style.setProperty(key, value);
    },
  );

  createEffect(
    () => currentAccent(),
    (accent) => {
      const root = document.documentElement;
      root.style.setProperty('--primary', accent);
      root.style.setProperty('--primary-foreground', foregroundForHex(accent));
      root.style.setProperty('--ring', accent);
      root.style.setProperty('--awaex-accent', accent);
    },
  );

  const copyCommand = () => {
    navigator.clipboard?.writeText('dotnet run --project src/awaex.Desktop').catch(() => { });
    toast.success('已复制运行命令', { description: 'dotnet run --project src/awaex.Desktop' });
  };

  return (
    <div class="awaex-page min-h-screen w-full overflow-x-hidden text-foreground">
      <div class="awaex-ambient pointer-events-none fixed inset-0 -z-10" />

      <header class="mx-auto flex max-w-7xl items-center justify-between px-6 py-6">
        <div class="flex items-center gap-3">
          <img src={`${import.meta.env.BASE_URL}awaex-icon.png`} alt="awaex" width="34" height="34" class="rounded-[10px]" />
          <div class="flex items-center gap-2.5">
            <span class="text-lg font-semibold tracking-tight">awaex</span>
            <Badge variant="secondary">Rex 跨平台客户端</Badge>
          </div>
        </div>
        <Button variant="outline" size="sm" onClick={copyCommand}>
          <Icon name="copy" size={14} /> 运行命令
        </Button>
      </header>

      <main class="mx-auto max-w-7xl px-6 pb-20">
        <section class="mb-10 max-w-2xl">
          <div class="mb-3 flex items-center gap-2 text-xs font-medium tracking-wide text-muted-foreground">
            <span class="awaex-accent-dot" />
            AwAUI 0.3.20 · Tailwind CSS v4 · .NET 11
          </div>
          <h1 class="text-4xl font-semibold tracking-tight sm:text-5xl">
            连接 Rex，回到你的终端。
          </h1>
          <p class="mt-4 text-sm leading-relaxed text-muted-foreground sm:text-base">
            恢复 <code class="awaex-code">GHOSTSNP</code> 快照，用 <code class="awaex-code">libghostty-vt</code> 渲染实时 VT 流；
            多 pane、浮动层、Find Bar、Kitty 图形、init.lua 插件与 {ALL_THEMES.length} 套 base16 主题，全部由纯 C# 驱动。
          </p>
        </section>

        <div class="grid items-start gap-8">
          {/* ── Real awaex window screenshot ── */}
          <section class="min-w-0">
            <div
              class="awaex-stage flex items-center justify-center overflow-hidden rounded-xl border border-border/60 bg-card/30 p-3 sm:p-5"
              onClick={() => {
                if (captionKey() === 'settings') setCaptionKey('main');
              }}
            >
              <div class="awaex-stage-shot" onClick={(e) => e.stopPropagation()}>
                <img
                  src={caption().src}
                  alt={caption().label}
                  class="block h-auto w-full select-none rounded-lg"
                  draggable="false"
                />
                <Show when={captionKey() === 'main'}>
                  <button
                    type="button"
                    class="awaex-stage-hotspot"
                    style={SHOT_HOTSPOTS.openSettings}
                    aria-label="打开设置"
                    onClick={() => setCaptionKey('settings')}
                  />
                </Show>
                <Show when={captionKey() === 'settings'}>
                  <button
                    type="button"
                    class="awaex-stage-dismiss"
                    aria-label="关闭设置"
                    onClick={() => setCaptionKey('main')}
                  />
                  <div class="awaex-stage-dialog" style={SHOT_HOTSPOTS.settingsWindow} />
                  <button
                    type="button"
                    class="awaex-stage-hotspot"
                    style={SHOT_HOTSPOTS.closeSettings}
                    aria-label="关闭设置"
                    onClick={() => setCaptionKey('main')}
                  />
                </Show>
              </div>
            </div>
          </section>

          {/* ── Implemented appearance features ── */}
          <aside>
            <Card class="awaex-control-card">
              <CardHeader class="pb-3">
                <CardTitle class="flex items-center gap-2 text-sm">
                  <Icon name="palette" size={15} /> 外观
                  <Badge variant="secondary" class="ml-auto text-[10px]">已实现</Badge>
                </CardTitle>
                <CardDescription>awaex 内置 base16 主题与窗口配置</CardDescription>
              </CardHeader>
              <CardContent class="pt-0">
                <Tabs defaultValue="themes">
                  <TabsList class="w-full max-w-2xl">
                    <TabsTrigger value="themes" class="flex-1">主题</TabsTrigger>
                    <TabsTrigger value="window" class="flex-1">窗口</TabsTrigger>
                  </TabsList>

                  <TabsContent value="themes" class="mt-4 space-y-4">
                    <div class="awaex-setting-row">
                      <span class="awaex-set-section-title pb-0!">Appearance</span>
                      <div class="flex gap-1">
                        <For each={APPEARANCES}>
                          {(mode) => (
                            <button
                              type="button"
                              class={['awaex-option-btn', { 'awaex-option-btn-active': appearance() === mode }]}
                              onClick={() => setAppearance(mode)}
                            >
                              {mode}
                            </button>
                          )}
                        </For>
                      </div>
                    </div>

                    <div class="awaex-setting-row">
                      <span class="awaex-set-section-title pb-0!">Accent Color</span>
                      <div class="flex items-center gap-2">
                        <button
                          type="button"
                          class={['awaex-option-btn', { 'awaex-option-btn-active': accentOverride() === 'Auto' }]}
                          onClick={() => setAccentOverride('Auto')}
                        >
                          Auto
                        </button>
                        <input
                          type="color"
                          class="awaex-accent-input"
                          aria-label="自定义强调色"
                          value={currentAccent()}
                          onInput={(e) => setAccentOverride(e.currentTarget.value)}
                        />
                      </div>
                    </div>

                    <div>
                      <div class="awaex-set-section-title">
                        Light Mode ({LIGHT_THEMES.length}){!resolvedDark() ? ' — Active' : ''}
                      </div>
                      <div class="awaex-theme-strip">
                        <For each={LIGHT_THEMES}>
                          {(theme) => (
                            <ThemeCard theme={theme} selected={lightTheme() === theme.id} onSelect={setLightTheme} />
                          )}
                        </For>
                      </div>
                    </div>
                    <div>
                      <div class="awaex-set-section-title">
                        Dark Mode ({DARK_THEMES.length}){resolvedDark() ? ' — Active' : ''}
                      </div>
                      <div class="awaex-theme-strip">
                        <For each={DARK_THEMES}>
                          {(theme) => (
                            <ThemeCard theme={theme} selected={darkTheme() === theme.id} onSelect={setDarkTheme} />
                          )}
                        </For>
                      </div>
                    </div>
                  </TabsContent>

                  <TabsContent value="window" class="mt-4 space-y-4">
                    <div>
                      <div class="awaex-set-section-title">Sidebar / Tab Placement</div>
                      <div class="space-y-1.5">
                        <For each={SIDEBAR_PLACEMENTS}>
                          {(item) => (
                            <div class="awaex-feature-row" data-active={item.active ? '' : undefined}>
                              <span class="text-xs font-medium">{item.label}</span>
                              <span class="text-[11px] text-muted-foreground">{item.detail}</span>
                              <Show when={item.active}>
                                <Badge variant="secondary" class="ml-auto text-[10px]">默认</Badge>
                              </Show>
                            </div>
                          )}
                        </For>
                      </div>
                      <p class="mt-2 text-[11px] leading-relaxed text-muted-foreground">
                        隐藏侧栏时标签自动移至终端上方；Left / Right 保留侧栏，Top / Bottom 折叠侧栏。
                      </p>
                    </div>

                    <Separator />

                    <div>
                      <div class="awaex-set-section-title">Window Backdrop</div>
                      <div class="flex flex-wrap gap-1.5">
                        <For each={WINDOW_BACKDROPS}>
                          {(b) => (
                            <Badge variant={b.active ? 'default' : 'outline'}>{b.label}</Badge>
                          )}
                        </For>
                      </div>
                    </div>

                    <Separator />

                    <div>
                      <div class="awaex-set-section-title">Appearance / Background</div>
                      <div class="flex flex-wrap gap-1.5">
                        <For each={APPEARANCE_SWITCHES}>
                          {(s) => <Badge variant="secondary">{s}</Badge>}
                        </For>
                      </div>
                    </div>
                  </TabsContent>
                </Tabs>
              </CardContent>
            </Card>
          </aside>
        </div>

        <footer class="mt-14 flex flex-wrap items-center justify-between gap-3 border-t border-border/60 pt-6 text-xs text-muted-foreground">
          <span>awaex 真实截图展示 · Solid 2 + Solid UI + Tailwind CSS v4</span>
          <span>替换截图见 <code class="awaex-code">SCREENSHOTS.md</code></span>
        </footer>
      </main>
      <Toaster position="bottom-right" richColors />
    </div>
  );
}
