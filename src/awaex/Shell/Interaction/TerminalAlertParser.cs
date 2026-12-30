using System;
using System.Collections.Generic;
using System.Text;

namespace awaex.Shell.Interaction;

// 流式检测 BEL 与 OSC 9 / OSC 777 通知；VT 流会按任意字节分块（APC 过滤会把 ESC 和 ']' 拆开送达），
// 因此未读完的序列要跨块保留，且不改动 VT 字节。
public sealed class TerminalAlertParser
{
  public sealed record Alerts(bool Bell, IReadOnlyList<(string Title, string Body)> Notifications);

  static readonly Alerts None = new(false, Array.Empty<(string, string)>());

  const int MaxOscBytes = 4096;
  enum State { Normal, Esc, Osc, OscEsc }

  State _state;
  readonly byte[] _osc = new byte[MaxOscBytes];
  int _oscLen;

  public static Alerts Scan(byte[]? data)
    => data is null || data.Length == 0 ? None : new TerminalAlertParser().Feed(data);

  public Alerts Feed(byte[]? data)
  {
    if (data is null || data.Length == 0) return None;
    bool bell = false;
    List<(string, string)>? notes = null;
    foreach (byte b in data)
    {
      switch (_state)
      {
        case State.Normal:
          if (b == 0x07) bell = true;
          else if (b == 0x1B) _state = State.Esc;
          break;
        case State.Esc:
          if (b == (byte)']') { _state = State.Osc; _oscLen = 0; }
          else if (b == 0x1B) _state = State.Esc;
          else _state = State.Normal;
          break;
        case State.Osc:
          if (b == 0x07) CompleteOsc(ref notes);
          else if (b == 0x1B) _state = State.OscEsc;
          else if (_oscLen < MaxOscBytes) _osc[_oscLen++] = b;
          else Reset();
          break;
        case State.OscEsc:
          if (b == (byte)'\\') CompleteOsc(ref notes);
          else if (b == 0x1B) _state = State.OscEsc;
          else if (b == (byte)']') { _state = State.Osc; _oscLen = 0; }
          else Reset();
          break;
      }
    }
    return new Alerts(bell, notes is not null ? notes : Array.Empty<(string, string)>());
  }

  void CompleteOsc(ref List<(string, string)>? notes)
  {
    string content = Encoding.UTF8.GetString(_osc, 0, _oscLen);
    Reset();
    int semi = content.IndexOf(';');
    if (semi <= 0) return;
    string id = content.Substring(0, semi);
    if (id != "9" && id != "777") return;
    string payload = content.Substring(semi + 1);
    string title;
    string body;
    if (id == "777")
    {
      string[] parts = payload.Split(';', 3);
      if (parts.Length < 3 || !parts[0].Trim().Equals("notify", StringComparison.OrdinalIgnoreCase)) return;
      title = parts[1].Trim();
      body = parts[2].Trim();
    }
    else
    {
      title = "awaex";
      body = payload.Trim();
    }
    if (title.Length == 0 && body.Length == 0) return;
    (notes ??= new List<(string, string)>()).Add((title, body));
  }

  void Reset()
  {
    _state = State.Normal;
    _oscLen = 0;
  }
}
