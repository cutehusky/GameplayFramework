namespace Service.ChatModule.Services;

public sealed record SentMessage(Guid Id, DateTime Timestamp, long SeqId, Guid? ReplyToMsgId);
