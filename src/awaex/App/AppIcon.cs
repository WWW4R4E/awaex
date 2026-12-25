using System;
using System.IO;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;

namespace awaex;

// 从嵌入 PNG 解码应用图标，供系统窗口图标与标题栏共用，避免依赖工作目录中的文件。
public static class AppIcon
{
  const string ResourceName = "awaex.Assets.app-icon.png";
  const string CacheKey = "awaex-app-icon";

  static byte[]? _pngBytes;
  static Bitmap? _bitmap;
  static ImageSource? _imageSource;

  public static byte[] PngBytes => _pngBytes ??= LoadResource();

  // Win32 后端将其转为大/小 HICON，经 WM_SETICON 应用到窗口与任务栏。
  public static Bitmap Bitmap => _bitmap ??= ImageDecoder.Decode(PngBytes);

  // 标题栏 <img> 的解码缓存源。
  public static ImageSource ImageSource => _imageSource ??= ImageSource.FromBytes(PngBytes, CacheKey);

  static byte[] LoadResource()
  {
    using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName)
      ?? throw new InvalidOperationException($"Missing embedded icon resource: {ResourceName}");
    using var buffer = new MemoryStream();
    stream.CopyTo(buffer);
    return buffer.ToArray();
  }
}
