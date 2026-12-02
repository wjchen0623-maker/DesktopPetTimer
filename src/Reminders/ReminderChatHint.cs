using System;

/// <summary>
/// 给聊天侧的最小事件信息：只包含邀请用户聊起某条日程所需的内容。
/// 聊天只能用固定句式，或在用户明确允许时交给模型；本地记录始终是权威来源。
/// </summary>
internal sealed class ReminderChatHint
{
    internal string EventId;
    internal string Title;
    internal string TargetText;
    internal string Greeting;
    internal DateTime LocalStart;
    internal DateTime LocalEnd;
    internal ReminderStatus Status;
}
