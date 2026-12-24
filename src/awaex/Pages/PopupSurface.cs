using AwAUI.UI;

namespace awaex.Pages;

/// <summary>
/// Shared foundation for awaex's in-app floating popovers (session switcher,
/// command palette, tab editor, activity popover, app menu and context menu).
///
/// Every popup carries <see cref="SurfaceClass"/> so its surface — translucent
/// background, blur, border, corner radius and shadow — is configured in one CSS
/// rule and driven by <c>--awaex-popover-bg</c>. Every popup also uses
/// <see cref="StopClick"/> so clicks inside the card never bubble into the
/// dismiss overlay behind it.
/// </summary>
public static class PopupSurface
{
	public const string SurfaceClass = "awaex-popover-surface";

	/// <summary>Keeps pointer/click interactions inside a popup from dismissing it.</summary>
	public static void StopClick(PointerEvent e) => e.StopPropagation();
}
