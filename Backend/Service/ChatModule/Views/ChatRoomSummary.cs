using Service.ChatModule.Models;

namespace Service.ChatModule.Services;


// A chat room as listed to one player, with its newest message (null when empty).
// Room.Player1/Player2 (direct rooms) or Room.Group (group rooms) are loaded.
public sealed record ChatRoomSummary(ChatRoom Room, Message? LastMessage, long LastSeenMessageSeqId);