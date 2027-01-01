using AwAUI.Imaging;
using awaex.Settings.Catalogs;

namespace awaex.Views.Settings;

// 把用户选的图片解码并缩成小图交给取色算法：透明像素先合成到灰底，避免透明区被当成纯黑。
public static class ThemeEditorImage
{
  public static RgbImage Load(string path, int target = 64)
  {
    using var bitmap = ImageDecoder.Load(path);
    int width = bitmap.Width, height = bitmap.Height;
    if (width <= 0 || height <= 0) return new RgbImage(1, 1, [128, 128, 128]);
    int tw = Math.Min(target, width), th = Math.Min(target, height);
    var pixels = new byte[tw * th * 3];
    for (int ty = 0; ty < th; ty++)
    {
      int y0 = ty * height / th, y1 = Math.Max(y0 + 1, (ty + 1) * height / th);
      for (int tx = 0; tx < tw; tx++)
      {
        int x0 = tx * width / tw, x1 = Math.Max(x0 + 1, (tx + 1) * width / tw);
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = y0; y < y1; y++)
          for (int x = x0; x < x1; x++)
          {
            var c = bitmap.GetPixel(x, y);
            double a = Math.Clamp(c.A, 0f, 1f);
            r += c.R * a + 0.5 * (1 - a);
            g += c.G * a + 0.5 * (1 - a);
            b += c.B * a + 0.5 * (1 - a);
            n++;
          }
        int i = (ty * tw + tx) * 3;
        pixels[i] = (byte)Math.Round(Math.Clamp(r / n, 0, 1) * 255);
        pixels[i + 1] = (byte)Math.Round(Math.Clamp(g / n, 0, 1) * 255);
        pixels[i + 2] = (byte)Math.Round(Math.Clamp(b / n, 0, 1) * 255);
      }
    }
    return new RgbImage(tw, th, pixels);
  }
}
