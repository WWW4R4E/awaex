using System;
using AwAUI;
using AwAUI.Platform;

namespace awaex.Pages;

/// <summary>
/// Bridges AwAUI's OS text-input / IME channel into the Rex terminal.
/// Hardware keydown events carry no <c>KeyEvent.Text</c> on desktop: the actual typed
/// character (Shift case, AltGr, non-US layouts, CJK composition) arrives here through
/// <c>ITextInputClient.Commit</c>. Attaching this to the focusable terminal host is what
/// makes <c>Element.CustomTextInputClient</c> receive <c>DispatchTextInput</c>.
/// </summary>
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

	/// <summary>
	/// Window-space rectangle of the terminal's text cursor. Linux Wayland text-input and
	/// X11 XIM use this to place the IME candidate window next to the cursor instead of
	/// falling back to the top-left corner of the window.
	/// </summary>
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
