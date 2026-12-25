using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using AwAUI.Platform;

namespace Awaex.Protocol;

/// <summary>构造 Rex block.event 鼠标/滚轮 payload；坐标为块内从 0 开始的单元格行列，与服务端 schema 一致。</summary>
public static class RexMouseMap
{
  public static string? PointerButtonName(PointerButtons button) => button switch
  {
    PointerButtons.Left => "left",
    PointerButtons.Right => "right",
    PointerButtons.Middle => "middle",
    PointerButtons.X1 => "four",
    PointerButtons.X2 => "five",
    _ => null,
  };

  public static IReadOnlyList<string> HeldButtonNames(PointerButtons buttons)
  {
    var names = new List<string>(5);
    if ((buttons & PointerButtons.Left) != 0) names.Add("left");
    if ((buttons & PointerButtons.Right) != 0) names.Add("right");
    if ((buttons & PointerButtons.Middle) != 0) names.Add("middle");
    if ((buttons & PointerButtons.X1) != 0) names.Add("four");
    if ((buttons & PointerButtons.X2) != 0) names.Add("five");
    return names;
  }

  public static string FormatModifiers(KeyModifiers mods)
  {
    var parts = new List<string>(4);
    if ((mods & KeyModifiers.Shift) != 0) parts.Add("shift");
    if ((mods & KeyModifiers.Control) != 0) parts.Add("ctrl");
    if ((mods & KeyModifiers.Alt) != 0) parts.Add("alt");
    if ((mods & KeyModifiers.Meta) != 0) parts.Add("super");
    return string.Join("+", parts);
  }

  public static JsonObject BuildMousePayload(string action, string? button, IReadOnlyList<string>? buttons,
    string mods, int x, int y)
  {
    var payload = new JsonObject
    {
      ["action"] = action,
      ["x"] = Math.Max(0, x),
      ["y"] = Math.Max(0, y),
    };
    if (!string.IsNullOrEmpty(button)) payload["button"] = button;
    if (!string.IsNullOrEmpty(mods)) payload["mods"] = mods;
    if (buttons is { Count: > 0 })
    {
      var held = new JsonObject();
      foreach (var name in buttons)
        if (!string.IsNullOrEmpty(name)) held[name] = true;
      if (held.Count > 0) payload["buttons"] = held;
    }
    return payload;
  }

  public static JsonObject BuildWheelPayload(double deltaX, double deltaY, string deltaMode,
    string mods, int x, int y)
  {
    var payload = new JsonObject
    {
      ["delta_mode"] = deltaMode,
      ["delta_x"] = deltaX,
      ["delta_y"] = deltaY,
      ["x"] = Math.Max(0, x),
      ["y"] = Math.Max(0, y),
    };
    if (!string.IsNullOrEmpty(mods)) payload["mods"] = mods;
    return payload;
  }
}
