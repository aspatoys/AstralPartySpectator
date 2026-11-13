namespace StandaloneSpectator;

public static partial class ServerErrorMessages
{
    public static string? ServerErrorMessage(short? code) => code switch
    {
        11001 => "房间无法加入，请重试。",
        11079 => "房间尚未开始。",
        11080 => "房间已经结束。",
        11081 => "观战码无效、已过期，或对应房间当前不可观战。",
        11082 => "观战人数已满。",
        11083 => "房间内有玩家离线，暂时无法观战。",
        12001 => "玩家不存在或 UID 无效。",
        12013 => "玩家信息尚未就绪，请稍后重试。",
        12014 => "玩家信息查询过于频繁，请稍后重试。",
        _ => code is null ? null : $"官方服务器拒绝请求（{code}）。"
    };
}
