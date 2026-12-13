namespace Service.ChatModule.Services;

public sealed record EditedMessage(Guid Id, DateTime EditedAt, long MutationSeqId);