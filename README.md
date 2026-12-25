<p align="center">
  <img src="icon.png" alt="awaex" width="96" height="96">
</p>

<h1 align="center">awaex</h1>

<p align="center">
  <a href="https://www.superlogical.com/rex"><strong>awaex</strong></a> 是一个基于
  <a href="https://github.com/AwAUI/AwAUI"><strong>AwAUI</strong></a>+ <strong>.NET 11</strong>、
  集成 <a href="https://github.com/ghostty-org/ghostty"><strong>libghostty</strong></a>
  的第三方桌面终端客户端，支持 Windows / macOS / Linux。
</p>

## 预览

|                    主页                     |                      设置                       |
| :-----------------------------------------: | :---------------------------------------------: |
| ![主页展示](solidjs2/public/awaex-main.png) | ![设置展示](solidjs2/public/awaex-settings.png) |

连接本机或远程 Rex Server 后，awaex 使用 `libghostty-vt` 渲染实时 VT 流，提供多会话、多窗口、分屏与浮动面板、scrollback 查找、Kitty 图形、init.lua 插件、系统通知与托盘，以及可搜索的图形化设置窗口。awaex 不随包捆绑 Rex，首次启动可在欢迎页选择由应用下载一份与 API 版本精确匹配的 Rex（下载到 awaex 私有目录并校验固定 SHA-256），也可以选择使用自己安装的 Rex 或远程服务器，随时可在 **设置 ▸ Server** 切换。设置统一保存在单个 JSON 文件（`%APPDATA%\awaex\settings.json`），无外部数据库。

```bash
dotnet run --project src/awaex.Desktop
```

默认自动发现本机 Rex 服务；也可用 `REX_SERVER` 或 `--endpoint` 指定（支持 `npipe://`、`unix://`、`ws://`、`wss://`）。

## Install

macOS (Apple silicon) and Linux (x86_64):

```bash
curl -fsSL https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.sh | sh
```

Windows (x64), in PowerShell:

```powershell
irm https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.ps1 | iex
```

默认安装最新 Release，并用 `SHA256SUMS.txt` 校验；指定版本可加 `--tag v0.x.y`（sh）或 `-Tag v0.x.y`（PowerShell），也可把脚本保存到本地后执行。Windows 加 `-Interactive` 可显示 NSIS 安装界面。

- Linux：下载 `linux-x64.tar.gz`，解压到 `~/.local/lib/awaex`，生成 `~/.local/bin/awaex` 启动器、`~/.local/share/applications/awaex.desktop` 菜单项与图标；
- macOS：下载 `osx-arm64-app.zip`，把 `awaex.app` 装到 `/Applications`（不可写时 `~/Applications`），清除隔离属性并生成 `~/.local/bin/awaex` 启动器；
- Windows：下载并运行 `win-x64-setup.exe`，装到 `%LOCALAPPDATA%\Programs\awaex`（无需管理员权限）。

Linux / macOS 若 `~/.local/bin` 不在 `PATH` 中，按提示加入即可；之后运行 `awaex` 启动。也可到 [Releases](https://github.com/WWW4R4E/awaex/releases) 手动下载 `setup.exe`、`.AppImage`、`.deb`、`.dmg` 或 `.pkg`。

## Uninstall

macOS and Linux:

```bash
curl -fsSL https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.sh | sh -s -- --uninstall
```

Windows:

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.ps1))) -Uninstall
```

## 快捷键

默认键位见 `src/awaex/Commands/CommandCatalog.cs`，可在 **设置 ▸ Shortcuts** 中录制、解绑或重置。以下为常用组合：

| 功能                              | Windows / Linux                            | macOS                                                                 |
| --------------------------------- | ------------------------------------------ | --------------------------------------------------------------------- |
| 命令面板                          | `Ctrl+Shift+P`                             | `Cmd+Shift+P`                                                         |
| 设置                              | `Ctrl+,`                                   | `Cmd+,`                                                               |
| 新建窗口 / 新建会话               | `Ctrl+Shift+T` / `Ctrl+Shift+N`            | `Cmd+T` / `Cmd+Shift+N`                                               |
| 切换窗口                          | `Ctrl+Tab` / `Ctrl+Shift+Tab`              | `Cmd+Shift+]` / `Cmd+Shift+[`                                         |
| 跳到第 1–9 个窗口（9 = 最后一个） | `Ctrl+Alt+1..9`                            | `Cmd+1..9`                                                            |
| 会话切换器 / 上、下一个会话       | `Ctrl+Shift+K` / `Ctrl+Alt+PgUp,PgDn`      | `Cmd+K`                                                               |
| 分屏：右 / 下 / 左 / 上 / 自动    | `Ctrl+Shift+D` / `E` / `←` / `↑` / `Enter` | `Cmd+D` / `Cmd+Shift+D` / `Cmd+Shift+←` / `Cmd+Shift+↑` / `Cmd+Enter` |
| 分屏焦点 / 下一个分屏             | `Ctrl+Alt+方向` / `Ctrl+Alt+]`、`[`        | `Cmd+Alt+方向` / `Cmd+]`、`[`                                         |
| 缩放分屏                          | `Ctrl+Alt+Z`                               | `Cmd+Alt+Z`                                                           |
| 复制 / 粘贴 / 全选                | `Ctrl+Shift+C` / `V` / `A`                 | `Cmd+C` / `V` / `A`                                                   |
| 查找 / 下一个 / 上一个            | `Ctrl+Shift+F` / `F3` / `Shift+F3`         | `Cmd+F` / `Cmd+G` / `Cmd+Shift+G`                                     |
| 增大 / 减小 / 重置字号            | `Ctrl+=` / `Ctrl+-` / `Ctrl+0`             | `Cmd+=` / `Cmd+-` / `Cmd+0`                                           |
| 关闭窗口 / 撤销关闭               | `Ctrl+Shift+W` / `Ctrl+Shift+Z`            | `Cmd+W` / `Cmd+Shift+Z`                                               |
| 切换侧栏 / 活动面板               | `Ctrl+Shift+/` / `Ctrl+Shift+.`            | `Cmd+/` / `Cmd+.`                                                     |

其余终端按键直接转发给 Rex，服务端 `init.lua` 的单键绑定优先于本地快捷键。

## 图标

侧栏和标签页的程序图标默认使用项目内置的 [MacTahoe Icon Theme](https://github.com/vinceliuice/MacTahoe-icon-theme) 精选图标集（`src/awaex/Assets/icons/MacTahoe/apps/`，仅含 CLI / 终端与开发工具相关图标及其别名映射，以控制产物体积）。这些图标来自 vinceliuice 的 MacTahoe Icon Theme，按 GPL-3.0 许可分发，原始许可与作者信息见同目录下的 `COPYING` 和 `AUTHORS`。

同时会从系统文件中查找更合适的图标，来源包括：

- 应用自己携带的图标目录，例如 Zed 的 external-agent registry 图标（`~/.local/share/zed/external_agents/registry/icons` 中的 Claude、Codex、OpenCode、Cursor、Gemini 等），以及其他应用数据目录下的 `icons` 文件夹；
- `.desktop` 桌面入口里的 `Icon=` 配置，搜索 `~/.local/share/applications`、`/usr/local/share/applications`、`/usr/share/applications`；
- 已安装的 freedesktop 桌面图标主题（如 La Capitaine、McMojave Circle、Papirus、Adwaita、hicolor 等），搜索 `~/.local/share/icons`、`~/.icons` 以及 `$XDG_DATA_DIRS/icons`。

在 **设置 ▸ Interface ▸ Tabs ▸ Program icon theme** 中可以：

- 选择 **Default (MacTahoe)**：优先使用内置 MacTahoe 图标，找不到时使用应用图标，最后回退到终端图标；
- 选择 **Shell 图标主题** 的 Nerd Font / Minimal：Shell 窗口改用对应 Shell 图标，不使用 MacTahoe 图标；
- 选择 **None**：不使用程序图标主题，回退显示终端图标；
- 点击 **Scan icon libraries** 扫描本机已安装的 freedesktop 图标主题，并从结果中选择指定主题；
- 选择会保存到 `settings.json` 并立即刷新侧栏/标签页图标。

如果完全找不到图标，会回退显示终端图标。系统主题与应用图标的版权和许可归各自项目所有。

## 开发

```bash
# 指定远端服务器（Tailscale 等走 wss://）
dotnet run --project src/awaex.Desktop -- --endpoint wss://rex.tail1234.ts.net

# 强制软件渲染 / 打开 DevTools（仅 Debug）
dotnet run --project src/awaex.Desktop -- --software --devtools

# 检查与测试
awaui check src/awaex
dotnet build awaex.slnx
dotnet test awaex.slnx
```

## 部署

推送 `v*` 标签会触发 `.github/workflows/release.yml`，用 NativeAOT 自包含发布三个 RID，并将安装包与 `SHA256SUMS.txt` 上传到 GitHub Release；同时把 `solidjs2` 前端构建部署到 GitHub Pages。手动在 Actions 里运行 `workflow_dispatch` 只做构建检查，不会创建 Release。

| 平台        | Release 资产（`awaex-<tag>-...`）                                         |
| ----------- | ------------------------------------------------------------------------- |
| Windows x64 | `win-x64.zip`、`win-x64-setup.exe`（NSIS 安装器）                         |
| Linux x64   | `linux-x64.tar.gz`、`linux-x64.AppImage`、`linux-x64.deb`                 |
| macOS arm64 | `osx-arm64.tar.gz`、`osx-arm64.dmg`、`osx-arm64.pkg`、`osx-arm64-app.zip` |

### 本地发布

以下命令与 CI 保持一致：先 NativeAOT 发布到 `publish/<rid>`，随即删掉 `.pdb` / `.dbg` 调试文件，再把运行所需文件打包为最终产物输出到 `dist/`。以 `TAG=v0.0.6` 为例，`-p:Version` 会写入 `AppVersion.Current`。发布需要目标平台的 NativeAOT 工具链（Linux / Debian 系需 `clang zlib1g-dev libicu-dev squashfs-tools` 与 `dpkg`（提供 `dpkg-deb`），macOS 需 Xcode 命令行工具，Windows 生成安装器需 NSIS）。

#### Windows x64（PowerShell）

```powershell
$tag = 'v0.0.6'
$ver = $tag -replace '^v', ''
$nums = ($ver.Split('.') + @('0','0','0','0'))[0..3]
$four = $nums -join '.'
$root = (Get-Location).Path

dotnet publish src/awaex.Desktop/awaex.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -p:Version="$ver" -o publish/win-x64
Get-ChildItem publish/win-x64 -Recurse -File | Where-Object { $_.Extension -in @('.pdb', '.dbg') } | Remove-Item -Force
New-Item -ItemType Directory -Force dist | Out-Null
Compress-Archive (Get-ChildItem publish/win-x64 -File).FullName "dist/awaex-$tag-win-x64.zip"
& "${env:ProgramFiles(x86)}\NSIS\makensis.exe" "/DTAG=$tag" "/DVERSION=$four" "/DOUTFILE=$root\dist\awaex-$tag-win-x64-setup.exe" "/DAWAEX_ROOT=$root" packaging/windows/awaex.nsi
```

#### Linux x64（bash）

```bash
tag=v0.0.6
ver=${tag#v}
dotnet publish src/awaex.Desktop/awaex.Desktop.csproj -c Release -r linux-x64 \
  --self-contained true -p:PublishAot=true -p:Version="$ver" -o publish/linux-x64
rm -f publish/linux-x64/*.pdb publish/linux-x64/*.dbg
mkdir -p dist

# 便携压缩包
tar -czf "dist/awaex-$tag-linux-x64.tar.gz" -C publish/linux-x64 .

# AppImage：把 awaex.Desktop 与 libghostty-vt.so 一起打成镜像
appdir=build/AppDir
mkdir -p "$appdir/usr/bin" "$appdir/usr/lib" \
         "$appdir/usr/share/applications" \
         "$appdir/usr/share/icons/hicolor/512x512/apps"
install -m 755 publish/linux-x64/awaex.Desktop "$appdir/usr/bin/awaex.Desktop"
install -m 644 publish/linux-x64/libghostty-vt.so "$appdir/usr/lib/libghostty-vt.so"
install -m 755 packaging/linux/AppRun "$appdir/AppRun"
install -m 644 packaging/linux/awaex-appimage.desktop "$appdir/awaex.desktop"
install -m 644 packaging/linux/awaex-appimage.desktop "$appdir/usr/share/applications/awaex.desktop"
install -m 644 icon.png "$appdir/awaex.png"
install -m 644 icon.png "$appdir/usr/share/icons/hicolor/512x512/apps/awaex.png"
ln -sf awaex.png "$appdir/.DirIcon"
curl -fsSL -o build/appimagetool \
  https://github.com/AppImage/AppImageKit/releases/download/continuous/appimagetool-x86_64.AppImage
chmod +x build/appimagetool
ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 build/appimagetool "$appdir" "dist/awaex-$tag-linux-x64.AppImage"

# .deb
deb=build/deb
mkdir -p "$deb/DEBIAN" "$deb/usr/lib/awaex" "$deb/usr/bin" \
         "$deb/usr/share/applications" "$deb/usr/share/icons/hicolor/512x512/apps"
install -m 755 publish/linux-x64/awaex.Desktop "$deb/usr/lib/awaex/awaex.Desktop"
install -m 644 publish/linux-x64/libghostty-vt.so "$deb/usr/lib/awaex/libghostty-vt.so"
install -m 755 packaging/linux/awaex-wrapper.sh "$deb/usr/bin/awaex"
install -m 644 packaging/linux/awaex.desktop "$deb/usr/share/applications/awaex.desktop"
install -m 644 icon.png "$deb/usr/share/icons/hicolor/512x512/apps/awaex.png"
cat > "$deb/DEBIAN/control" <<EOF
Package: awaex
Version: $ver
Section: utils
Priority: optional
Architecture: amd64
Maintainer: WWW4R4E <noreply@github.com>
Description: Rex cross-platform terminal client
 NativeAOT AwAUI client for Rex Server.
EOF
dpkg-deb --build --root-owner-group "$deb" "dist/awaex-$tag-linux-x64.deb"
```

#### macOS arm64（bash）

```bash
tag=v0.0.6
ver=${tag#v}
dotnet publish src/awaex.Desktop/awaex.Desktop.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true -p:Version="$ver" -o publish/osx-arm64
rm -f publish/osx-arm64/*.pdb publish/osx-arm64/*.dbg
mkdir -p dist
tar -czf "dist/awaex-$tag-osx-arm64.tar.gz" -C publish/osx-arm64 .

app=build/awaex.app
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
install -m 755 publish/osx-arm64/awaex.Desktop "$app/Contents/MacOS/awaex.Desktop"
install -m 644 publish/osx-arm64/libghostty-vt.dylib "$app/Contents/MacOS/libghostty-vt.dylib"
install -m 644 src/awaex.Desktop/app.icns "$app/Contents/Resources/app.icns"
sed "s/__VERSION__/$ver/g" packaging/macos/Info.plist > "$app/Contents/Info.plist"
codesign --force --deep --sign - "$app"
hdiutil create -volname awaex -srcfolder "$app" -ov -format UDZO "dist/awaex-$tag-osx-arm64.dmg"
pkgbuild --component "$app" --identifier com.awaex.client --version "$ver" \
  --install-location /Applications "dist/awaex-$tag-osx-arm64.pkg"
ditto -c -k --sequesterRsrc --keepParent "$app" "dist/awaex-$tag-osx-arm64-app.zip"
```

macOS 产物为 ad-hoc 签名，首次打开需右键 → 打开放行。打包脚本位于 `packaging/`，图标由 `scripts/generate-icons.py` 从根目录 `icon.png` 生成。