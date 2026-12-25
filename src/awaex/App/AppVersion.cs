namespace awaex;

// 客户端版本号的唯一来源：设置页展示、控制握手上报 Rex Server、调试摘要均取此处。
// Current 由构建时 MSBuild $(Version) 生成，CI 通过 -p:Version 传入发布 tag。
public static partial class AppVersion
{
}
