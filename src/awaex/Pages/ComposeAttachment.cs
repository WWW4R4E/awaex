using AwAUI.UI;

namespace awaex.Pages;

/// <summary>One file attached to a pane's compose buffer (cached alongside its draft text).</summary>
public sealed record ComposeAttachment(
	string Key,
	string Name,
	string Path,
	string Content,
	ImageSource? Preview);
