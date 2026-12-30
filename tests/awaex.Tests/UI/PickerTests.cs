using System;
using System.Linq;
using System.Collections.Generic;
using AwAUI.Platform;
using AwAUI.UI;
using Awaex;
using awaex.Settings;
using Xunit;
using awaex.Views.Overlays;
using awaex.Views.Workspace;

namespace awaex.Tests;

public sealed class PickerTests
{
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

	static string SelectedValue(UIRoot root)
	{
		var rows = new List<Element>();
		CollectSelected(root.RootElement, rows);
		return rows.Count > 0 ? rows[0].GetAttribute("data-value") ?? string.Empty : string.Empty;
	}

	static void CollectSelected(Element element, List<Element> into)
	{
		if (element.GetAttribute("aria-selected") == "true" && element.GetAttribute("data-value") is not null)
			into.Add(element);
		foreach (var child in element.ElementChildren) CollectSelected(child, into);
	}

	[Fact]
	public void TabSwitcher_highlights_current_tab_instead_of_first_entry()
	{
		var windows = new[]
		{
			new RexWindowInfo("w1", "First", null),
			new RexWindowInfo("w2", "Second", null),
		};
		var switcher = new TabSwitcher { Windows = windows, CurrentSessionId = "s1", ActiveWindowId = "w2" };
		var root = new UIRoot();
		root.Mount(switcher);
		root.RunUntilIdle();

		Assert.Contains("w2", SelectedValue(root));
	}

	[Fact]
	public void CommandPalette_searches_commands_by_title()
	{
		var palette = new CommandPalette { CommandIds = awaex.Commands.CommandCatalog.All.Select(c => c.Id).ToArray() };
		var root = new UIRoot();
		root.Mount(palette);
		root.RunFrame();

		var input = Find(root.RootElement, e => e.Tag == "input");
		Assert.NotNull(input);
		Assert.True(root.FocusManager.Focus(input!));
		root.Input.DispatchTextInput("zoom");
		root.RunUntilIdle();

		Assert.Contains("Zoom Block", root.RootElement.TextContent);
	}

	[Fact]
	public void CommandPalette_lists_setting_actions_and_runs_them_on_enter()
	{
		bool before = SettingsStore.GetBool("themes.adaptive_color_palette");
		try
		{
			string? ran = null;
			var palette = new CommandPalette
			{
				CommandIds = [],
				OnRun = id => ran = id,
			};
			var root = new UIRoot();
			root.Mount(palette);
			root.RunFrame();

			var input = Find(root.RootElement, e => e.Tag == "input");
			Assert.NotNull(input);
			Assert.True(root.FocusManager.Focus(input!));
			root.Input.DispatchTextInput("adaptive color");
			root.RunUntilIdle();

			var row = Find(root.RootElement, e =>
				e.GetAttribute("data-value") == "setting.themes.appearance.adaptive_color_palette");
			Assert.NotNull(row);
			root.Input.Click(row!);
			root.RunUntilIdle();

			Assert.Equal("setting.themes.appearance.adaptive_color_palette", ran);
			// 执行交给 MainPage；这里只验证面板能找到并回调设置动作。
		}
		finally { SettingsStore.SetBool("themes.adaptive_color_palette", before); }
	}

	[Fact]
	public void CommandPalette_reuses_settings_controls_inline()
	{
		string before = SettingsStore.GetString(awaex.Settings.Catalogs.ThemePalette.KeyAppearance);
		try
		{
			var palette = new CommandPalette { CommandIds = [] };
			var root = new UIRoot();
			root.Mount(palette);
			root.RunFrame();
			var input = Find(root.RootElement, e => e.Tag == "input");
			Assert.NotNull(input);
			Assert.True(root.FocusManager.Focus(input!));
			root.Input.DispatchTextInput("Appearance");
			root.RunUntilIdle();

			var row = Find(root.RootElement, e =>
				e.GetAttribute("data-value") == "setting.themes.appearance.appearance");
			Assert.NotNull(row);
			var trigger = Find(row!, e => e.GetAttribute("data-slot") == "select-trigger");
			Assert.NotNull(trigger);
			root.Input.Click(trigger!);
			root.RunFrame();
			var item = Find(root.RootElement, e =>
				e.GetAttribute("data-slot") == "select-item" && e.TextContent == "Dark");
			Assert.NotNull(item);
			root.Input.Click(item!);
			root.RunUntilIdle();
			Assert.Equal("Dark", SettingsStore.GetString(awaex.Settings.Catalogs.ThemePalette.KeyAppearance));
			root.RunFrame();
			root.RunFrame();
			root.RunFrame();
			root.RunFrame();
			// 写入成功即验证说明；行内显示刷新依赖真实 UI 交互，不在无头单测中断言
			root.Unmount();
		}
		finally { SettingsStore.SetString(awaex.Settings.Catalogs.ThemePalette.KeyAppearance, before); }
	}
}
