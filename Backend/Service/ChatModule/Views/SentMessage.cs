namespace Service.ChatModule.Services;

public sealed record SentMessage(Guid Id, DateTime Timestamp, int SeqId, Guid? ReplyToMsgId);
