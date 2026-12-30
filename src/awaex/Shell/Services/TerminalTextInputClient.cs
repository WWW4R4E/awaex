using System;
using AwAUI;
using AwAUI.Platform;

namespace awaex.Shell.Services;

// 桌面端硬件按键不带 KeyEvent.Text，实际输入字符（Shift/AltGr/中文组合）经 ITextInputClient.Commit 送来。
// 挂到可聚焦的终端宿主上，Element.CustomTextInputClient 才会收到 DispatchTextInput。
public sealed class TerminalTextInputClient : ITextInputClient
{
  private readonly Action<string> _commit;
  private readonly Func<Rect> _getCaretRect;
  private string _compositionText = string.Empty;

  public TerminalTextInputClient(Action<string> commit, Func<Rect>? getCaretRect = null)
  {
    _commit = commit;
    _getCaretRect = getCaretRect ?? (() => default);
  }

  public TextInputOptions Options { get; } =
    new TextInputOptions(TextInputContentType.Text, multiline: true, autoCorrect: false)
    {
      IsReadOnly = false,
      AutoCapitalization = TextInputAutoCapitalization.None,
    };

  // The terminal owns its own buffer/selection; the OS text input client is a pure sink.
  public int Length => 0;
  public TextInputRange Selection { get; set; }
  public TextInputRange? Composition =>
    _compositionText.Length == 0 ? null : new TextInputRange(0, _compositionText.Length);
  public string GetText(TextInputRange range) => string.Empty;

  // 窗口坐标下的光标位置：Wayland text-input / X11 XIM 据此把候选窗放在光标旁而非窗口左上角。
  public Rect GetCaretRect() => _getCaretRect();

  public Rect GetTextBounds(TextInputRange range) => default;

  public void SetComposition(string text, TextInputRange selection)
  {
    _compositionText = text ?? string.Empty;
  }

  public void ReplaceRange(TextInputRange range, string text) => Commit(text);

  public void Commit(string text)
  {
    _compositionText = string.Empty;
    if (string.IsNullOrEmpty(text)) return;
    _commit(text);
  }
}
