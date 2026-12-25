using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Awaex.Protocol;

/// <summary>把按键描述（如 "ctrl+c"、"arrow_up"）转成 Rex client.key 键对象（snake_case 的 W3C code + mods）。</summary>
public static class RexKeyMap
{
  private static readonly HashSet<string> Modifiers = new(StringComparer.OrdinalIgnoreCase)
  {
    "shift", "ctrl", "control", "alt", "option", "super", "cmd", "command", "meta", "win",
    "caps_lock", "num_lock",
  };

  private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
  {
    ["esc"] = "escape",
    ["escape"] = "escape",
    ["return"] = "enter",
    ["enter"] = "enter",
    ["left"] = "arrow_left",
    ["right"] = "arrow_right",
    ["up"] = "arrow_up",
    ["down"] = "arrow_down",
    ["arrow_left"] = "arrow_left",
    ["arrow_right"] = "arrow_right",
    ["arrow_up"] = "arrow_up",
    ["arrow_down"] = "arrow_down",
    ["del"] = "delete",
    ["delete"] = "delete",
    ["bs"] = "backspace",
    ["backspace"] = "backspace",
    ["tab"] = "tab",
    ["space"] = "space",
    ["spacebar"] = "space",
    [" "] = "space",
    ["home"] = "home",
    ["end"] = "end",
    ["insert"] = "insert",
    ["pageup"] = "page_up",
    ["page_up"] = "page_up",
    ["pgup"] = "page_up",
    ["pagedown"] = "page_down",
    ["page_down"] = "page_down",
    ["pgdn"] = "page_down",
    ["caps_lock"] = "caps_lock",
    ["num_lock"] = "num_lock",
    ["print_screen"] = "print_screen",
    ["scroll_lock"] = "scroll_lock",
    ["pause"] = "pause",
    ["help"] = "help",
    ["context_menu"] = "context_menu",
    ["shift"] = "shift_left",
    ["ctrl"] = "control_left",
    ["control"] = "control_left",
    ["alt"] = "alt_left",
    ["option"] = "alt_left",
    ["super"] = "meta_left",
    ["cmd"] = "meta_left",
    ["meta"] = "meta_left",
    ["`"] = "backquote",
    ["backquote"] = "backquote",
    ["-"] = "minus",
    ["minus"] = "minus",
    ["="] = "equal",
    ["equal"] = "equal",
    ["["] = "bracket_left",
    ["bracket_left"] = "bracket_left",
    ["]"] = "bracket_right",
    ["bracket_right"] = "bracket_right",
    ["\\"] = "backslash",
    ["backslash"] = "backslash",
    [";"] = "semicolon",
    ["semicolon"] = "semicolon",
    ["'"] = "quote",
    ["quote"] = "quote",
    [","] = "comma",
    ["comma"] = "comma",
    ["."] = "period",
    ["period"] = "period",
    ["/"] = "slash",
    ["slash"] = "slash",
  };

  // US-layout shifted punctuation: character -> (physical key, unshifted code point).
  private static readonly Dictionary<char, (string Key, int Codepoint)> ShiftedPunctuation = new()
  {
    ['!'] = ("digit_1", '1'),
    ['@'] = ("digit_2", '2'),
    ['#'] = ("digit_3", '3'),
    ['$'] = ("digit_4", '4'),
    ['%'] = ("digit_5", '5'),
    ['^'] = ("digit_6", '6'),
    ['&'] = ("digit_7", '7'),
    ['*'] = ("digit_8", '8'),
    ['('] = ("digit_9", '9'),
    [')'] = ("digit_0", '0'),
    ['_'] = ("minus", '-'),
    ['+'] = ("equal", '='),
    ['{'] = ("bracket_left", '['),
    ['}'] = ("bracket_right", ']'),
    ['|'] = ("backslash", '\\'),
    [':'] = ("semicolon", ';'),
    ['"'] = ("quote", '\''),
    ['<'] = ("comma", ','),
    ['>'] = ("period", '.'),
    ['?'] = ("slash", '/'),
    ['~'] = ("backquote", '`'),
  };

  public static JsonObject Parse(string descriptor)
  {
    if (!TryParse(descriptor, out var key, out var error))
      throw new ArgumentException(error, nameof(descriptor));
    return key!;
  }

  public static bool TryParse(string descriptor, out JsonObject? key, out string? error)
  {
    key = null;
    error = null;
    if (string.IsNullOrWhiteSpace(descriptor))
    {
      error = "Key descriptor is empty.";
      return false;
    }

    // A real space is text, not a separator. " " and "space" both mean the space bar.
    if (descriptor == " ") descriptor = "space";

    var parts = descriptor.Split('+');
    var mods = new HashSet<string>(StringComparer.Ordinal);
    var keyParts = new List<string>();
    for (int i = 0; i < parts.Length; i++)
    {
      var part = parts[i].Trim();
      if (part.Length == 0)
      {
        // "shift++" means shift plus a literal '+'.
        if (i > 0 && i == parts.Length - 1) keyParts.Add("+");
        continue;
      }
      if (Modifiers.Contains(part) && i < parts.Length - 1)
      {
        mods.Add(NormalizeModifier(part));
      }
      else
      {
        keyParts.Add(part);
      }
    }
    if (keyParts.Count == 0)
    {
      error = $"No primary key in descriptor '{descriptor}'.";
      return false;
    }
    var primary = string.Join("+", keyParts);

    string physicalKey;
    string text = string.Empty;
    int unshiftedCodepoint = 0;
    string consumedMods = string.Empty;

    bool hasControlCombo = mods.Contains("ctrl") || mods.Contains("alt") || mods.Contains("super");
    if (primary.Length == 1 && primary[0] != ' ')
    {
      char c = primary[0];
      if (c >= 'a' && c <= 'z')
      {
        physicalKey = "key_" + c;
        bool shift = mods.Contains("shift");
        // Bindings such as ctrl+n match on unshifted_codepoint so they follow the
        // keyboard layout. It must be present even when a control combo types no text.
        unshiftedCodepoint = c;
        if (!hasControlCombo)
        {
          text = shift ? char.ToUpperInvariant(c).ToString() : c.ToString();
          consumedMods = shift ? "shift" : string.Empty;
        }
      }
      else if (c >= 'A' && c <= 'Z')
      {
        char lower = char.ToLowerInvariant(c);
        physicalKey = "key_" + lower;
        mods.Add("shift");
        unshiftedCodepoint = lower;
        if (!hasControlCombo)
        {
          text = c.ToString();
          consumedMods = "shift";
        }
      }
      else if (c >= '0' && c <= '9')
      {
        physicalKey = "digit_" + c;
        unshiftedCodepoint = c;
        if (!hasControlCombo) text = c.ToString();
      }
      else if (ShiftedPunctuation.TryGetValue(c, out var shifted))
      {
        physicalKey = shifted.Key;
        mods.Add("shift");
        unshiftedCodepoint = shifted.Codepoint;
        if (!hasControlCombo)
        {
          text = c.ToString();
          consumedMods = "shift";
        }
      }
      else if (Names.TryGetValue(primary, out var punctKey))
      {
        physicalKey = punctKey;
        unshiftedCodepoint = c;
        if (!hasControlCombo) text = c.ToString();
      }
      else
      {
        error = $"Unsupported key '{c}' in descriptor '{descriptor}'.";
        return false;
      }
    }
    else if (Names.TryGetValue(primary, out var named))
    {
      physicalKey = named;
      if (named == "space" && !mods.Contains("ctrl") && !mods.Contains("alt") && !mods.Contains("super"))
      {
        text = " ";
        unshiftedCodepoint = ' ';
      }
    }
    else if (primary.StartsWith("key_", StringComparison.OrdinalIgnoreCase) ||
         primary.StartsWith("digit_", StringComparison.OrdinalIgnoreCase) ||
         primary.StartsWith("numpad_", StringComparison.OrdinalIgnoreCase) ||
         (primary.Length == 2 && primary[0] == 'f' && primary[1] >= '1' && primary[1] <= '9') ||
         (primary.Length == 3 && primary[0] == 'f' &&
          int.TryParse(primary.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int fn) &&
          fn >= 10 && fn <= 24))
    {
      physicalKey = primary.ToLowerInvariant();
    }
    else
    {
      error = $"Unsupported key descriptor '{descriptor}'.";
      return false;
    }

    // Canonical Rex modifier order: shift, ctrl, alt, super, caps_lock, num_lock.
    var orderedMods = new List<string>(4);
    foreach (var m in new[] { "shift", "ctrl", "alt", "super", "caps_lock", "num_lock" })
    {
      if (mods.Contains(m)) orderedMods.Add(m);
    }

    key = new JsonObject
    {
      ["key"] = physicalKey,
      ["mods"] = string.Join("+", orderedMods),
      ["consumed_mods"] = consumedMods,
      ["text"] = text,
      ["unshifted_codepoint"] = unshiftedCodepoint,
      ["composing"] = false,
      ["action"] = "press",
    };
    return true;
  }

  private static string NormalizeModifier(string mod) => mod.ToLowerInvariant() switch
  {
    "control" => "ctrl",
    "option" => "alt",
    "cmd" or "command" or "meta" or "win" => "super",
    _ => mod.ToLowerInvariant(),
  };
}
