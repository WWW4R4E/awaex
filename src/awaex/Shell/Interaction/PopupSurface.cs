using AwAUI.UI;

namespace awaex.Shell.Interaction;

// 所有浮在内容之上的表面的统一材质，调整设计语言时只改这一处。
// 边框、文字、模糊、阴影对所有表面共用，各预设之间只换底色。底色由 CommonSettings 按设置的透明度
// 写到根节点变量上，这里只读：菜单读 --awaex-menu-bg，浮层与窄条读 --awaex-popover-bg，互不兜底。
public static class PopupSurface
{
  const string FrameClass = "border border-border text-popover-foreground backdrop-blur-[20px] shadow-[0_18px_48px_rgba(0,_0,_0,_0.45)]";

  // 贴在内容上的窄条用更轻的模糊与阴影。
  const string BarFrameClass = "border border-border text-popover-foreground backdrop-blur-sm shadow-[0_4px_16px_rgba(0,0,0,0.25)]";

  const string MenuTintClass = "bg-[var(--awaex-menu-bg)]";
  const string PopoverTintClass = "bg-[var(--awaex-popover-bg)]";

  // 菜单（应用菜单、右键菜单）。
  public const string MenuClass = "rounded-[10px] " + MenuTintClass + " " + FrameClass;

  // 通用浮层（对话框、命令面板、会话切换、撰写框）。
  public const string SurfaceClass = "rounded-[10px] " + PopoverTintClass + " " + FrameClass;

  // 贴在内容上的窄条（查找条、错误横幅），圆角由使用方自定。
  public const string BarClass = PopoverTintClass + " " + BarFrameClass;

  public static void StopClick(PointerEvent e) => e.StopPropagation();
}
