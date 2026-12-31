using System;
using System.Collections.Generic;

namespace awaex.Settings;

// 中英文搜索别名与分类关键词：同时匹配英文源文案与本地化文案（含中文组合查询）。
public static class SettingsSearchAliases
{
  static readonly (string Needle, string Aliases)[] ChineseAliases =
  [
    ("language", "语言 国际化 多语言"),
    ("font", "字体 字形 字族"),
    ("size", "大小 字号"),
    ("line height", "行高"),
    ("theme", "主题 配色 外观"),
    ("appearance", "外观 主题"),
    ("dark", "深色 暗色"),
    ("transparent", "透明 背景"),
    ("backdrop", "背景 材质 毛玻璃 亚克力 云母"),
    ("titlebar", "标题栏"),
    ("cursor", "光标"),
    ("scroll", "滚动"),
    ("copy", "复制"),
    ("paste", "粘贴"),
    ("selection", "选择 选中 前景色 背景色 颜色"),
    ("selection colors", "选择颜色 选中颜色 前景色 背景色"),
    ("shortcut", "快捷键 按键"),
    ("key", "快捷键 按键"),
    ("notification", "通知 提示"),
    ("toast", "通知 提示"),
    ("bell", "响铃 铃声"),
    ("badge", "角标 徽标"),
    ("idle", "空闲"),
    ("status", "状态"),
    ("plugin", "插件"),
    ("host", "主机 远程"),
    ("ssh", "远程 代理"),
    ("log", "日志"),
    ("animation", "动画"),
    ("scale", "缩放"),
    ("sidebar", "侧栏"),
    ("block", "块 分屏 面板"),
    ("split", "分屏"),
    ("tab", "标签"),
    ("sound", "声音 音效"),
    ("tray", "托盘"),
    ("gpu", "显卡 渲染"),
    ("vsync", "垂直同步"),
    ("fps", "帧率"),
    ("login", "开机 自启"),
    ("update", "更新"),
    ("blink", "闪烁"),
    ("ligature", "连字"),
    ("opacity", "透明度"),
    ("folder", "目录 文件夹"),
    ("toolbar", "工具栏"),
    ("shell", "Shell 终端 解释器"),
    ("powershell", "PowerShell 终端 解释器"),
  ];

  // 命令搜索别名：搜索框输入“命令面板”“打开设置”这类指令文案时，也能定位到对应快捷键行。
  static readonly (string Needle, string Aliases)[] CommandAliases =
  [
    ("command palette", "命令面板 指令面板 搜索命令"),
    ("settings", "设置 偏好设置"),
    ("new window", "新建窗口 新窗口 新标签"),
    ("new session", "新建会话 新会话"),
    ("close window", "关闭窗口"),
    ("change session", "切换会话 会话切换"),
    ("toggle sidebar", "切换侧栏 侧栏"),
    ("find", "查找 搜索"),
    ("copy", "复制"),
    ("paste", "粘贴"),
    ("split", "分屏"),
    ("zoom block", "缩放面板 最大化面板"),
    ("font", "字体 字号"),
    ("full screen", "全屏"),
    ("theme", "主题 配色"),
    ("rename", "重命名"),
    ("diagnostics", "诊断 开发者"),
    ("reload plugins", "重载插件 刷新插件"),
    ("refresh", "刷新"),
    ("undo", "撤销 恢复关闭"),
    ("move", "移动 交换"),
    ("balance", "平衡 均分"),
    ("float", "浮动层 浮层 浮窗"),
    ("scroll", "滚动"),
    ("select all", "全选"),
    ("activity", "活动 代理活动"),
    ("appearance", "外观 深浅色"),
    ("toolbar layout", "工具栏布局 侧栏布局"),
    ("window", "窗口"),
  ];

  public static string KeywordsFor(string label, string section, string extra, string categoryId)
  {
    var text = (label + " " + section + " " + extra).ToLowerInvariant();
    var aliases = new List<string> { CategoryKeywords(categoryId) };
    foreach (var (needle, words) in ChineseAliases)
    {
      if (text.Contains(needle, StringComparison.Ordinal))
        aliases.Add(words);
    }
    // shortcuts.commands.* 行的标签是命令标题，补充命令侧的中文别名（不依赖英文原文）。
    if (categoryId == "shortcuts" && label.StartsWith("shortcuts.commands.", StringComparison.Ordinal))
    {
      foreach (var (needle, words) in CommandAliases)
      {
        if (text.Contains(needle, StringComparison.Ordinal))
          aliases.Add(words);
      }
    }

    return string.Join(' ', aliases) + (extra.Length > 0 ? " " + extra : string.Empty);
  }

  public static string CategoryTitle(string categoryId)
  {
    foreach (var c in SettingsIcons.Categories)
      if (c.Id == categoryId) return c.Label;
    return categoryId;
  }

  static string CategoryKeywords(string categoryId) => categoryId switch
  {
    "language" => "语言 国际化 多语言",
    "general" => "常规 安装 更新 连接",
    "interface" => "界面 外观 窗口 标签 分屏",
    "themes" => "主题 配色 外观 深色 浅色",
    "terminal" => "终端 字体 光标 滚动 复制 粘贴",
    "shortcuts" => "快捷键 按键 命令",
    "notifications" => "通知 提醒 提示",
    "plugins" => "插件 脚本 扩展",
    "remote-hosts" => "远程 主机 服务器 ssh",
    "developer" => "开发者 诊断 日志 调试",
    "server" => "服务器 状态 本机",
    "shells" => "shell 终端 解释器",
    "integrations" => "集成 扩展 外部工具",
    _ => string.Empty,
  };
}
