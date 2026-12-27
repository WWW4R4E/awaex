using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using awaex.Settings;

namespace awaex.Desktop;

// 宿主侧提示音。系统通知在安静模式或权限不足时会静默，这里按 tone 补一声短音。
// 各平台共用同一套代码合成的 WAV，不依赖系统提示音方案或外部音效包，避免平台音色不一、Linux 缺工具时没声音。
static class NotificationSound
{
  const int SampleRate = 44100;

  [DllImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = true)]
  static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

  const uint SndAsync = 0x0001;
  const uint SndNoDefault = 0x0002;
  const uint SndMemory = 0x0004;

  readonly record struct Note(double Start, double Freq, double Length, double Gain, double Decay, double Brightness);

  readonly record struct Clip(double Length, Note[] Notes, bool Bell);

  static readonly object Gate = new();
  static GCHandle _pinned;
  static Process? _player;

  public static void Play(string sound)
  {
    double volume = Math.Clamp(SettingsStore.GetDouble("interface.sound_volume"), 0, 1);
    if (volume <= 0) return;

    byte[] wav = RenderWav(sound, volume);
    if (OperatingSystem.IsWindows()) PlayOnWindows(wav);
    else if (OperatingSystem.IsMacOS()) PlayOnUnix(wav, mac: true);
    else if (OperatingSystem.IsLinux()) PlayOnUnix(wav, mac: false);
  }

  static Clip ClipFor(string sound) => sound switch
  {
    // 上行琶音 + 高音闪尾，明确表示完成且带一点轻快感。
    "Success" or "Done" => new(0.85, [
      new(0.000, 659.25, 0.30, 0.34, 10.0, 0.45),
      new(0.075, 783.99, 0.30, 0.34, 10.0, 0.45),
      new(0.150, 1046.50, 0.55, 0.40, 7.5, 0.55),
      new(0.240, 1318.51, 0.30, 0.14, 14.0, 0.35),
    ], false),

    // 下行小三度，低亮度、短促收尾，提示失败但不刺耳。
    "Error" => new(0.60, [
      new(0.00, 415.30, 0.18, 0.32, 12.0, 0.18),
      new(0.14, 311.13, 0.38, 0.36, 8.0, 0.14),
    ], false),

    // 两声轻快上行短点，表示仍在处理，不抢注意力。
    "Loading" or "Working" => new(0.32, [
      new(0.00, 880.00, 0.09, 0.20, 16.0, 0.35),
      new(0.07, 1174.66, 0.14, 0.22, 14.0, 0.35),
    ], false),

    // 终端 BEL 用单声低一点的柔和峰鸣，和通知的双响高亮铃音拉开听感。
    "Bell" => new(0.65, [
      new(0.00, 880.00, 0.55, 0.22, 9.0, 0.10),
    ], true),

    // 通知提醒用双响铃，靠非整数倍泛音做出金属铃的灵动感。
    "Attention" => new(1.25, [
      new(0.00, 1318.51, 0.85, 0.24, 0.0, 0.0),
      new(0.16, 1567.98, 0.85, 0.20, 0.0, 0.0),
    ], true),

    // 默认提示：柔和的上行二音“啵”一下。
    _ => new(0.55, [
      new(0.00, 587.33, 0.25, 0.28, 11.0, 0.35),
      new(0.08, 880.00, 0.35, 0.26, 9.0, 0.40),
    ], false),
  };

  static byte[] RenderWav(string sound, double volume)
  {
    Clip clip = ClipFor(sound);
    int count = (int)(clip.Length * SampleRate);
    double[] mix = new double[count];
    foreach (Note note in clip.Notes)
    {
      if (clip.Bell) AddBell(mix, note);
      else AddNote(mix, note);
    }

    // 44 字节标准 PCM 头 + 单声道 16bit 数据。
    int dataBytes = count * 2;
    byte[] wav = new byte[44 + dataBytes];
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(0), 0x46464952);          // "RIFF"
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), (uint)(36 + dataBytes));
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(8), 0x45564157);          // "WAVE"
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(12), 0x20746D66);         // "fmt "
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(16), 16);
    BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20), 1);                  // PCM
    BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22), 1);                  // 单声道
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24), SampleRate);
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(28), SampleRate * 2);
    BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32), 2);
    BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34), 16);
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(36), 0x61746164);         // "data"
    BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), (uint)dataBytes);

    // 音量直接烘进采样，Linux 上不依赖播放器各自的音量参数；tanh 软限幅防叠加削波，首尾淡入淡出防爆音。
    double master = Math.Clamp(volume, 0, 1) * 1.15;
    int fade = (int)(0.004 * SampleRate);
    for (int i = 0; i < count; i++)
    {
      double s = Math.Tanh(mix[i] * master);
      if (i < fade) s *= (double)i / fade;
      if (i >= count - fade) s *= (double)(count - 1 - i) / fade;
      BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), (short)Math.Round(s * short.MaxValue));
    }
    return wav;
  }

  // 加法合成带 2~4 次泛音的柔和音色，快速起音 + 指数衰减模拟敲击。
  static void AddNote(double[] mix, Note n)
  {
    int start = (int)(n.Start * SampleRate);
    int len = (int)(n.Length * SampleRate);
    int attack = Math.Max(1, (int)(0.006 * SampleRate));
    int release = Math.Max(1, (int)(0.02 * SampleRate));
    double phase = 0;
    for (int i = 0; i < len && start + i < mix.Length; i++)
    {
      double t = (double)i / SampleRate;
      double env = Math.Min(1.0, (double)(i + 1) / attack)
        * Math.Min(1.0, (double)(len - i) / release)
        * Math.Exp(-n.Decay * t);
      phase += 2 * Math.PI * n.Freq / SampleRate;
      double tone = Math.Sin(phase)
        + n.Brightness * 0.45 * Math.Sin(phase * 2)
        + n.Brightness * 0.22 * Math.Sin(phase * 3)
        + n.Brightness * 0.12 * Math.Sin(phase * 4);
      mix[start + i] += tone * env * n.Gain;
    }
  }

  // 铃音用非整数倍泛音（2.76x、4.07x 等），高次泛音衰减更快，听感清亮有回响。
  static void AddBell(double[] mix, Note n)
  {
    ReadOnlySpan<double> ratios = [1.0, 2.0, 2.76, 4.07, 5.4];
    ReadOnlySpan<double> levels = [1.0, 0.42, 0.24, 0.12, 0.06];
    int start = (int)(n.Start * SampleRate);
    int len = (int)(n.Length * SampleRate);
    int attack = Math.Max(1, (int)(0.004 * SampleRate));
    int release = Math.Max(1, (int)(0.02 * SampleRate));
    for (int p = 0; p < ratios.Length; p++)
    {
      double freq = n.Freq * ratios[p];
      if (freq > SampleRate * 0.45) continue;
      double decay = 7.0 + p * 4.5;
      double phase = 0;
      for (int i = 0; i < len && start + i < mix.Length; i++)
      {
        double t = (double)i / SampleRate;
        double env = Math.Min(1.0, (double)(i + 1) / attack)
          * Math.Min(1.0, (double)(len - i) / release)
          * Math.Exp(-decay * t);
        phase += 2 * Math.PI * freq / SampleRate;
        mix[start + i] += Math.Sin(phase) * env * n.Gain * levels[p];
      }
    }
  }

  static void PlayOnWindows(byte[] wav)
  {
    try
    {
      lock (Gate)
      {
        if (_pinned.IsAllocated)
        {
          PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
          _pinned.Free();
        }
        // 异步播放期间缓冲区必须保持固定，直到下一次播放替换它。
        _pinned = GCHandle.Alloc(wav, GCHandleType.Pinned);
        PlaySound(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SndAsync | SndMemory | SndNoDefault);
      }
    }
    catch { /* 无音频设备时保持静默，通知仍以视觉形式送达。 */ }
  }

  static void PlayOnUnix(byte[] wav, bool mac)
  {
    string dir = Path.Combine(Path.GetTempPath(), "awaex-sounds");
    string file = Path.Combine(dir, $"{Guid.NewGuid():N}.wav");
    try
    {
      Directory.CreateDirectory(dir);
      foreach (string old in Directory.EnumerateFiles(dir, "*.wav"))
      {
        try
        {
          if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromMinutes(1)) File.Delete(old);
        }
        catch { }
      }
      File.WriteAllBytes(file, wav);
    }
    catch { return; }

    // macOS 自带 afplay；Linux 按常见桌面环境依次尝试，任一可用的播放器即可。
    IReadOnlyList<(string Exe, string[] Args)> players = mac
      ? [("afplay", [file])]
      : [
          ("paplay", [file]),
          ("pw-play", [file]),
          ("aplay", ["-q", file]),
          ("canberra-gtk-play", ["-f", file]),
          ("ffplay", ["-nodisp", "-autoexit", "-loglevel", "quiet", file]),
          ("mpv", ["--no-video", "--really-quiet", file]),
        ];

    Process? started = null;
    foreach ((string exe, string[] args) in players)
    {
      try
      {
        ProcessStartInfo psi = new(exe)
        {
          UseShellExecute = false,
          CreateNoWindow = true,
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        started = Process.Start(psi);
        if (started is not null) break;
      }
      catch { /* 该播放器不存在，尝试下一个。 */ }
    }

    if (started is null)
    {
      TryDelete(file);
      return;
    }

    lock (Gate)
    {
      if (_player is { } previous)
      {
        try { if (!previous.HasExited) previous.Kill(); } catch { }
        try { previous.Dispose(); } catch { }
      }
      _player = started;
    }
  }

  static void TryDelete(string file)
  {
    try { File.Delete(file); }
    catch { }
  }
}
