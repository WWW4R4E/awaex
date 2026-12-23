using System;
using System.Linq;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using awaex.Commands;
using awaex.Pages;
using awaex.Settings;
using Xunit;

namespace awaex.Tests;

/// <summary>
/// Toolbar layout semantics: hiding the sidebar must move the tabs to the
/// bar above the terminal, not make them disappear.
/// </summary>
public sealed class SidebarFoldTests
{
	static RawKeyEvent Down(PhysicalKey key, KeyModifiers mods = KeyModifiers.None) =>
		new(RawKeyEventType.Down, key, mods, false, 0, TimeSpan.Zero);

	static Element? Find(Element element, Func<Element, bool> predicate)
	{
		if (predicate(element)) return element;
		foreach (var child in element.ElementChildren)
		{
			var found = Find(child, predicate);
			if (found is not null) return found;
		}
		return null;
	}

	static Element? FindClass(Element element, string cls) => Find(element, e => e.Classes.Contains(cls));

	[Fact]
	public void Folding_sidebar_moves_tabs_to_the_top_bar_and_back()
	{
		bool previousVisible = SettingsStore.GetBool("interface.sidebar_visible", true);
		string previousPlacement = SettingsStore.GetString("interface.tab_placement", "Right");
		string previousChord = ShortcutStore.Raw("view.toggleSidebar");
		ShortcutStore.Reset("view.toggleSidebar"); // deterministic default: ctrl+shift+/
		try
		{
			var root = new UIRoot();
			root.Mount(new MainPage());
			root.RunFrame();

			// Single top toolbar comes from AppTitleBar; the second row only appears when folded.
			Assert.NotNull(FindClass(root.RootElement, "awaex-titlebar"));
			Assert.Null(FindClass(root.RootElement, "awaex-topbar"));
			Assert.Null(FindClass(root.RootElement, "awaex-topbar-tabs")); // sidebar layout

			root.Input.DispatchKey(Down(PhysicalKey.Slash, KeyModifiers.Control | KeyModifiers.Shift));
			root.RunFrame();

			// Collapsed layout: session pill + tab strip live in the top bar.
			Assert.NotNull(FindClass(root.RootElement, "awaex-topbar-tabs"));
			Assert.NotNull(FindClass(root.RootElement, "awaex-topbar-session"));
			Assert.False(SettingsStore.GetBool("interface.sidebar_visible", true));
			Assert.Equal("Top", SettingsStore.GetString("interface.tab_placement", "Right"));
			Assert.NotNull(FindClass(root.RootElement, "awaex-terminal-host"));

			root.Input.DispatchKey(Down(PhysicalKey.Slash, KeyModifiers.Control | KeyModifiers.Shift));
			root.RunFrame();

			Assert.Null(FindClass(root.RootElement, "awaex-topbar-tabs"));
			Assert.True(SettingsStore.GetBool("interface.sidebar_visible", true));
			Assert.Equal("Right", SettingsStore.GetString("interface.tab_placement", "Right"));

			// Settings ▸ Interface ▸ Tab Placement pushes the same layout back to the main window.
			var apply = SettingsBridge.ApplyTabPlacement;
			Assert.NotNull(apply);
			apply!("Top");
			root.RunFrame();
			Assert.NotNull(FindClass(root.RootElement, "awaex-topbar-tabs"));
			apply!("Right");
			root.RunFrame();
			Assert.Null(FindClass(root.RootElement, "awaex-topbar-tabs"));
		}
		finally
		{
			SettingsStore.SetString("shortcuts.view.toggleSidebar", previousChord);
			SettingsStore.SetBool("interface.sidebar_visible", previousVisible);
			SettingsStore.SetString("interface.tab_placement", previousPlacement);
			SettingsBridge.ApplyTabPlacement = null;
		}
	}
}
