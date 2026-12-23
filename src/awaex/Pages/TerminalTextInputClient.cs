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

	public TerminalTextInputClient(Action<string> commit) => _commit = commit;

	public TextInputOptions Options { get; } =
		new TextInputOptions(TextInputContentType.Text, multiline: true, autoCorrect: false)
		{
			IsReadOnly = false,
			AutoCapitalization = TextInputAutoCapitalization.None,
		};

	// The terminal owns its own buffer/selection; the OS text input client is a pure sink.
	public int Length => 0;
	public TextInputRange Selection { get; set; }
	public TextInputRange? Composition => null;
	public string GetText(TextInputRange range) => string.Empty;
	public Rect GetCaretRect() => default;
	public Rect GetTextBounds(TextInputRange range) => default;
	public void SetComposition(string text, TextInputRange selection) { }
	public void ReplaceRange(TextInputRange range, string text) => Commit(text);

	public void Commit(string text)
	{
		if (string.IsNullOrEmpty(text)) return;
		_commit(text);
	}
}
