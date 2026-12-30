using System;
using System.Linq;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using Xunit;
using awaex.Views.Settings.Widgets;

namespace awaex.Tests;

public sealed class SettingsEditableValueTests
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

	[Fact]
	public void Double_click_opens_inline_input()
	{
		var platform = new HeadlessPlatform();
		var options = new WindowOptions { Size = new Size(900, 700) };
		var window = (HeadlessWindow)platform.CreateWindow(options);
		using var host = new UIHost(window, new SoftwareRenderBackend(),
			new DefaultTextEngine(new FontCollection()),
			platform.Dispatcher, platform.HeadlessSettings, options);
		window.Show();
		host.Mount(new SettingsEditableValue
		{
			Value = "[\"Segoe UI Emoji\"]",
			DefaultValue = "[]",
			InputClass = "w-[280px]",
		});
		host.RunFrame();

		var target = Find(host.Root.RootElement, e => e.Classes.Contains("cursor-text"));
		Assert.NotNull(target);
		var center = target!.BoundingRect.Center;
		for (int i = 0; i < 2; i++)
		{
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Down, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
			host.RunFrame();
			window.SendPointer(new RawPointerEvent(RawPointerEventType.Up, PointerType.Mouse, 1,
				center, PointerButtons.Left, PointerButtons.None, KeyModifiers.None, TimeSpan.FromMilliseconds(16)));
			host.RunFrame();
		}
		Assert.NotNull(Find(host.Root.RootElement, e => e is InputElement));
	}
}
