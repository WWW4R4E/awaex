using AwAUI.UI;

namespace awaex.UI;

public sealed record ComposeAttachment(
  string Key,
  string Name,
  string Path,
  string Content,
  ImageSource? Preview);
