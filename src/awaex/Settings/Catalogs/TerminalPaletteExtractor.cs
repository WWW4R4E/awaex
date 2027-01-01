using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace awaex.Settings.Catalogs;

// 缩放后的小图，RGB 紧凑排列；与 AwAUI 解耦以便算法可单测。
public sealed record RgbImage(int Width, int Height, byte[] Pixels);

public sealed record TerminalPalette(
  IReadOnlyList<string> Ansi,
  string Background,
  string Foreground,
  string Cursor,
  string SelectionBackground,
  string SelectionForeground);

// 从图片提取终端调色板：带权 k-means 聚类出主色 → 按色相归入 ANSI 槽位 →
// 背景前景按明暗模式从亮度分位取。全程确定性，无随机数。
public static class TerminalPaletteExtractor
{
  // ANSI 槽位 1..6 的目标色相：红 绿 黄 蓝 品红 青。
  static readonly int[] HueTargets = [0, 120, 60, 240, 300, 180];
  static readonly string[] FallbackAnsi = ["#cc5555", "#55cc55", "#cccc55", "#5555cc", "#cc55cc", "#55cccc"];

  public static TerminalPalette Extract(RgbImage image, bool dark)
  {
    var pixels = Sample(image);
    var clusters = KMeans(pixels, 12);
    var normal = AssignHues(clusters);

    var ansi = new string[Theme.AnsiCount];
    for (int i = 0; i < 6; i++)
    {
      var c = normal[i] ?? HexToRgb(FallbackAnsi[i]);
      ansi[i + 1] = ToHex(FitAnsi(c, dark, bright: false));
      ansi[i + 9] = ToHex(FitAnsi(c, dark, bright: true));
    }

    var bg = BackgroundFor(pixels, dark);
    var fg = ForegroundFor(bg, dark);
    ansi[0] = dark ? bg : fg;
    ansi[7] = dark ? fg : bg;
    ansi[8] = ToHex(Blend(HexToRgb(bg), HexToRgb(fg), dark ? 0.45 : 0.55));
    ansi[15] = dark ? ToHex(Blend(HexToRgb(fg), (255, 255, 255), 0.4)) : bg;

    string accent = ansi[dark ? 9 : 1];
    // 光标用主色里最饱和的一支，比固定蓝色更贴合图片。
    string cursor = MostSaturated(normal) is { } sat ? ToHex(FitAnsi(sat, dark, bright: false)) : accent;
    string selection = Theme.Blend(bg, cursor, dark ? 0.35 : 0.25);
    return new TerminalPalette(ansi, bg, fg, cursor, selection, fg);
  }

  sealed class Pixel(byte r, byte g, byte b, double weight)
  {
    public readonly byte R = r, G = g, B = b;
    public readonly double Weight = weight;
  }

  sealed class Cluster(double r, double g, double b, double weight)
  {
    public double R = r, G = g, B = b, Weight = weight;
  }

  // 整幅取样；饱和的中间调权重最高，近黑近白的像素权重低但仍保留，灰度图也能出结果。
  static List<Pixel> Sample(RgbImage image)
  {
    var list = new List<Pixel>(image.Width * image.Height);
    int stride = Math.Max(1, (int)Math.Sqrt((double)image.Width * image.Height / 4096));
    for (int y = 0; y < image.Height; y += stride)
      for (int x = 0; x < image.Width; x += stride)
      {
        int i = (y * image.Width + x) * 3;
        byte r = image.Pixels[i], g = image.Pixels[i + 1], b = image.Pixels[i + 2];
        double max = Math.Max(r, Math.Max(g, b));
        double sat = max <= 0 ? 0 : (max - Math.Min(r, Math.Min(g, b))) / (double)max;
        double v = max / 255.0;
        double mid = 1 - Math.Abs(v - 0.5) * 1.4;
        double weight = Math.Max(0.05, mid) * (0.2 + sat * 1.6);
        list.Add(new Pixel(r, g, b, weight));
      }
    return list;
  }

  // 按色相分位取种子（确定性），再做加权重心迭代。
  static List<Cluster> KMeans(List<Pixel> pixels, int k)
  {
    var seeds = new List<Cluster>(k);
    var ordered = pixels.OrderBy(p => Hue(p.R, p.G, p.B)).ToList();
    double total = ordered.Sum(p => p.Weight);
    double acc = 0, next = total / (k * 2);
    foreach (var p in ordered)
    {
      acc += p.Weight;
      if (acc >= next && seeds.Count < k)
      {
        seeds.Add(new Cluster(p.R, p.G, p.B, 0));
        next += total / k;
      }
    }
    if (seeds.Count == 0) seeds.Add(new Cluster(128, 128, 128, 0));
    var clusters = seeds;
    for (int iter = 0; iter < 10; iter++)
    {
      var sum = clusters.Select(c => new Cluster(0, 0, 0, 0)).ToList();
      foreach (var p in pixels)
      {
        int best = 0;
        double bestD = double.MaxValue;
        for (int c = 0; c < clusters.Count; c++)
        {
          double d = Dist2(p, clusters[c]);
          if (d < bestD) { bestD = d; best = c; }
        }
        sum[best].R += p.R * p.Weight;
        sum[best].G += p.G * p.Weight;
        sum[best].B += p.B * p.Weight;
        sum[best].Weight += p.Weight;
      }
      var nextClusters = new List<Cluster>(clusters.Count);
      for (int c = 0; c < clusters.Count; c++)
        if (sum[c].Weight > 0)
          nextClusters.Add(new Cluster(sum[c].R / sum[c].Weight, sum[c].G / sum[c].Weight, sum[c].B / sum[c].Weight, sum[c].Weight));
      if (nextClusters.Count == 0) break;
      clusters = nextClusters;
    }
    return clusters;
  }

  // 每个目标色相分配最近的簇，一簇一槽；灰簇与距离过远的簇不用，留空由回退色补。
  // 簇数多于槽位数，相邻色相（蓝 / 紫）才不会被合并成一个簇。
  static (double R, double G, double B)?[] AssignHues(List<Cluster> clusters)
  {
    var result = new (double, double, double)?[HueTargets.Length];
    var vivid = clusters.Where(c => Saturation(c.R, c.G, c.B) >= 0.12).ToList();
    var pairs = (from i in Enumerable.Range(0, HueTargets.Length)
                 from c in vivid
                 select (i, c, d: HueDistance(Hue(c.R, c.G, c.B), HueTargets[i]))).OrderBy(p => p.d).ToList();
    var taken = new bool[HueTargets.Length];
    var used = new HashSet<Cluster>();
    foreach (var (i, c, d) in pairs)
    {
      if (taken[i] || used.Contains(c) || d > 70) continue;
      taken[i] = true;
      used.Add(c);
      result[i] = (c.R, c.G, c.B);
    }
    return result;
  }

  // 深色主题把 ANSI 色提亮到可读区间，亮色再亮一档；浅色主题反过来压暗。
  static (double R, double G, double B) FitAnsi((double R, double G, double B) c, bool dark, bool bright)
  {
    double max = Math.Max(c.R, Math.Max(c.G, c.B));
    double delta = max - Math.Min(c.R, Math.Min(c.G, c.B));
    double s = max <= 0 ? 0 : delta / max;
    double v = max / 255.0;
    double h = Hue((int)c.R, (int)c.G, (int)c.B);
    if (dark)
    {
      s = Math.Max(s, 0.45);
      v = Math.Clamp(v, 0.62, bright ? 1.0 : 0.86);
      if (bright) v = Math.Min(1.0, v + 0.14);
    }
    else
    {
      s = Math.Max(s, 0.55);
      v = Math.Clamp(v, 0.30, bright ? 0.62 : 0.55);
      if (bright) v = Math.Min(0.66, v + 0.10);
    }
    return HsvToRgb(h, s, v);
  }

  static (double R, double G, double B)? MostSaturated((double, double, double)?[] colors)
  {
    (double, double, double)? best = null;
    double bestS = -1;
    foreach (var c in colors)
    {
      if (c is not { } rgb) continue;
      double max = Math.Max(rgb.Item1, Math.Max(rgb.Item2, rgb.Item3));
      double s = max <= 0 ? 0 : (max - Math.Min(rgb.Item1, Math.Min(rgb.Item2, rgb.Item3))) / max;
      if (s > bestS) { bestS = s; best = c; }
    }
    return best;
  }

  // 深色取最暗的四分之一像素做背景并压到 V ≤ 0.20；浅色取最亮的并抬到 V ≥ 0.92。
  static string BackgroundFor(List<Pixel> pixels, bool dark)
  {
    var ordered = pixels.OrderBy(p => Luma(p.R, p.G, p.B)).ToList();
    int count = Math.Max(1, ordered.Count / 4);
    var slice = dark ? ordered.Take(count) : ordered.Skip(ordered.Count - count);
    double r = 0, g = 0, b = 0, w = 0;
    foreach (var p in slice) { r += p.R * p.Weight; g += p.G * p.Weight; b += p.B * p.Weight; w += p.Weight; }
    var (h, s, v) = Hsv((byte)(r / w), (byte)(g / w), (byte)(b / w));
    return dark ? ToHex(HsvToRgb(h, Math.Max(s, 0.12), Math.Min(v, 0.20)))
                : ToHex(HsvToRgb(h, Math.Max(s, 0.08), Math.Max(v, 0.92)));
  }

  // 前景沿用背景色相、降低饱和，保证与背景同冷暖。
  static string ForegroundFor(string background, bool dark)
  {
    var rgb = HexToRgb(background);
    var (h, _, _) = Hsv((byte)rgb.R, (byte)rgb.G, (byte)rgb.B);
    return dark ? ToHex(HsvToRgb(h, 0.18, 0.93)) : ToHex(HsvToRgb(h, 0.30, 0.16));
  }

  static double Dist2(Pixel p, Cluster c)
  {
    double dr = p.R - c.R, dg = p.G - c.G, db = p.B - c.B;
    return dr * dr + dg * dg + db * db;
  }

  static double Saturation(double r, double g, double b)
  {
    double max = Math.Max(r, Math.Max(g, b));
    return max <= 0 ? 0 : (max - Math.Min(r, Math.Min(g, b))) / max;
  }

  static double Luma(double r, double g, double b) => 0.2126 * r + 0.7152 * g + 0.0722 * b;

  static double HueDistance(double a, double b)
  {
    double d = Math.Abs(a - b) % 360;
    return d > 180 ? 360 - d : d;
  }

  static double Hue(double r, double g, double b)
  {
    double max = Math.Max(r, Math.Max(g, b));
    double delta = max - Math.Min(r, Math.Min(g, b));
    if (delta <= 0) return 0;
    double hue = max == r ? 60 * (((g - b) / delta) % 6)
      : max == g ? 60 * ((b - r) / delta + 2)
      : 60 * ((r - g) / delta + 4);
    return hue < 0 ? hue + 360 : hue;
  }

  static (double H, double S, double V) Hsv(byte r, byte g, byte b)
  {
    double max = Math.Max(r, Math.Max(g, b)) / 255.0;
    double delta = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;
    return (Hue(r, g, b), max <= 0 ? 0 : delta / max, max);
  }

  static (double R, double G, double B) HsvToRgb(double h, double s, double v)
  {
    double c = v * s;
    double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
    double m = v - c;
    double sector = h / 60;
    (double r, double g, double b) = sector switch
    {
      < 1 => (c, x, 0.0),
      < 2 => (x, c, 0.0),
      < 3 => (0.0, c, x),
      < 4 => (0.0, x, c),
      < 5 => (x, 0.0, c),
      _ => (c, 0.0, x),
    };
    return ((r + m) * 255, (g + m) * 255, (b + m) * 255);
  }

  static (double R, double G, double B) HexToRgb(string hex)
  {
    CommonSettings.TryParseHexRgb(hex, out var rgb);
    return (rgb.R, rgb.G, rgb.B);
  }

  static (double R, double G, double B) Blend((double R, double G, double B) a, (double R, double G, double B) b, double t)
    => (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

  static string ToHex((double R, double G, double B) c) => string.Create(CultureInfo.InvariantCulture,
    $"#{(byte)Math.Round(Math.Clamp(c.R, 0, 255)):X2}{(byte)Math.Round(Math.Clamp(c.G, 0, 255)):X2}{(byte)Math.Round(Math.Clamp(c.B, 0, 255)):X2}");
}
