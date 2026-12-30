using AwAUI.UI;

namespace awaex.Shell.Models;

public sealed record ComposeAttachment(
  string Key,
  string Name,
  string Path,
  string Content,
  ImageSource? Preview);
