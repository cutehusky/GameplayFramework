namespace Service.ChatModule.Views;

public sealed record MessageReactions(Guid MessageId, List<ReactionInfo> Reactions);
public sealed record ReactionInfo(Guid PlayerId, string Reaction, DateTime Timestamp);
