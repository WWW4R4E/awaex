using System;
using System.IO;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;

namespace awaex;

/// <summary>
/// 应用图标资源：从嵌入的 PNG 解码，供窗口系统图标（<see cref="AwAUI.UI.WindowOptions.Icon"/>）
/// 与标题栏标志共用，避免依赖运行时工作目录中的文件。
/// </summary>
public static class AppIcon
{
	const string ResourceName = "awaex.Assets.app-icon.png";
	const string CacheKey = "awaex-app-icon";

	static byte[]? _pngBytes;
	static Bitmap? _bitmap;
	static ImageSource? _imageSource;

	public static byte[] PngBytes => _pngBytes ??= LoadResource();

	/// <summary>Win32 后端会把它转成大/小 HICON 并通过 WM_SETICON 应用到窗口与任务栏。</summary>
	public static Bitmap Bitmap => _bitmap ??= ImageDecoder.Decode(PngBytes);

	/// <summary>标题栏 <c>&lt;img&gt;</c> 使用的解码缓存源。</summary>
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
