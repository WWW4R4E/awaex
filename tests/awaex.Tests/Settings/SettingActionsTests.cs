using System;
using System.Linq;
using AwAUI.UI;
using awaex.Settings;
using Xunit;
using awaex.Views.Settings.Pages;

namespace awaex.Tests;

public sealed class SettingActionsTests
{
	static Element? Find(Element e, Func<Element, bool> p)
	{
		if (p(e)) return e;
		foreach (var c in e.ElementChildren) { var f = Find(c, p); if (f is not null) return f; }
		return null;
	}

	[Fact]
	public void Setting_actions_cover_visible_rows_and_execute_toggle_and_cycle()
	{
		var all = SettingActionCatalog.All;
		Assert.Contains(all, a => a.Id == "setting.themes.appearance.adaptive_color_palette" && a.Kind == SettingActionCatalog.KindToggle);
		Assert.Contains(all, a => a.Id == "setting.themes.appearance.appearance" && a.Kind == SettingActionCatalog.KindCycle);
		Assert.Contains(all, a => a.Kind == SettingActionCatalog.KindOpen);

		bool before = SettingsStore.GetBool("themes.adaptive_color_palette");
		try
		{
			Assert.True(SettingActionCatalog.Execute(SettingActionCatalog.Find("setting.themes.appearance.adaptive_color_palette")!));
			Assert.NotEqual(before, SettingsStore.GetBool("themes.adaptive_color_palette"));
		}
		finally { SettingsStore.SetBool("themes.adaptive_color_palette", before); }

		string beforeMode = SettingsStore.GetString("themes.appearance");
		try
		{
			Assert.True(SettingActionCatalog.Execute(SettingActionCatalog.Find("setting.themes.appearance.appearance")!));
			Assert.NotEqual(beforeMode, SettingsStore.GetString("themes.appearance"));
		}
		finally { SettingsStore.SetString("themes.appearance", beforeMode); }
	}

	[Fact]
	public void Settings_window_mounts_with_pending_setting_focus()
	{
		SettingsBridge.PendingSettingFocusId = "themes.appearance.adaptive_color_palette";
		try
		{
			var root = new UIRoot();
			root.Mount(new SettingsPage());
			root.RunUntilIdle();

			var row = Find(root.RootElement, e => e.GetAttribute("data-setting-id") == "themes.appearance.adaptive_color_palette");
			Assert.NotNull(row);
			Assert.Equal("true", row!.GetAttributeOverride("data-settings-focus"));
		}
		finally { SettingsBridge.PendingSettingFocusId = string.Empty; }
	}
}
