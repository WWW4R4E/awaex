namespace awaex.Settings;

// 是否让官方 Rex.app 跟随 awaex 的 tab 选中态；服务端 active_window_id 始终是权威状态。
public enum OfficialTabFollowMode
{
  Off,
  Receive,
  Both,
}

public static class OfficialTabFollowSettings
{
  public const string SettingKey = "general.official_tab_follow";

  public static OfficialTabFollowMode Current
  {
    get => SettingsStore.GetString(SettingKey).ToLowerInvariant() switch
    {
      "off" => OfficialTabFollowMode.Off,
      "receive" => OfficialTabFollowMode.Receive,
      _ => OfficialTabFollowMode.Both,
    };
  }

  public static bool FollowInOfficial => Current == OfficialTabFollowMode.Both;
}
