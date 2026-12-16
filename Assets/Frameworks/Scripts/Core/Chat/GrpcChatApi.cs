using Frameworks.Scripts.Core.Profile;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Frameworks.Scripts.Utils;
using System.Linq;
using Frameworks.Scripts.Core.Auth.Services;
using System.Globalization;
using P = GrcpAPI.Chat.Dtos;

namespace Frameworks.Scripts.Core.Chat
{
    internal sealed class GrpcChatApi : IChatApi
    {
        private readonly GrpcSession _session;
        private readonly P.Chat.ChatClient _client;

        private readonly IPlayerProfileApi _profiles;

        internal GrpcChatApi(GrpcSession session, IPlayerProfileApi profiles)
        {
            _session = session;
            _profiles = profiles;
            _client = new P.Chat.ChatClient(session.Channel);
        }

        public async UniTask<PageResult<ChatRoomInfo>> ListRoomsAsync(string cursor = null, int limit = 0,
            CancellationToken cancellationToken = default)
        {
            var request = new P.ListRoomsRequest();
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListRoomsAsync(request, options), cancellationToken);
            var result = new PageResult<ChatRoomInfo>
            {
                Items = reply.Rooms.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
            await ChatApi.ResolvePlayersAsync(result.Items.Select(room => room.LastMessage), cancellationToken, _profiles);
            return result;
        }

        public async UniTask<ChatRoomInfo> GetRoomAsync(string roomId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.RoomIdRequest();
            request.RoomId = roomId ?? string.Empty;
            var reply = await _session.Call(options => _client.GetRoomAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<string> OpenDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.OpenDirectRoomRequest();
            request.PlayerId = playerId ?? string.Empty;
            var reply = await _session.Call(options => _client.OpenDirectRoomAsync(request, options), cancellationToken);
            return reply.RoomId;
        }

        public async UniTask<ChatRoomInfo> GetDirectRoomAsync(string playerId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var request = new P.GetDirectRoomRequest();
                request.PlayerId = playerId ?? string.Empty;
                var reply = await _session.Call(options => _client.GetDirectRoomAsync(request, options), cancellationToken);
                return Map(reply);
            }
            catch (RestApiException exception) when (exception.StatusCode == 404)
            {
                return null;
            }
        }

        public async UniTask<ChatRoomInfo> GetGroupRoomAsync(string groupId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.GetGroupRoomRequest();
            request.GroupId = groupId ?? string.Empty;
            var reply = await _session.Call(options => _client.GetGroupRoomAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<PageResult<ChatMessageInfo>> ListMessagesAsync(string roomId,
            string cursor = null, int limit = 0, CancellationToken cancellationToken = default)
        {
            var request = new P.ListMessagesRequest();
            request.RoomId = roomId ?? string.Empty;
            request.Limit = limit;
            request.Cursor = cursor ?? string.Empty;
            var reply = await _session.Call(options => _client.ListMessagesAsync(request, options), cancellationToken);
            var result = new PageResult<ChatMessageInfo>
            {
                Items = reply.Messages.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
            await ChatApi.ResolvePlayersAsync(result.Items, cancellationToken, _profiles);
            return result;
        }

        public async UniTask<PageResult<ChatMessageInfo>> CatchUpMessagesAsync(string roomId, long seqId,
            CancellationToken token)
        {
            var request = new P.ListMessagesRequest();
            request.RoomId = roomId ?? string.Empty;
            request.Limit = 100;
            request.Cursor = seqId.ToString(CultureInfo.InvariantCulture);
            request.Forward = true;
            var reply = await _session.Call(options => _client.ListMessagesAsync(request, options), token);
            var result = new PageResult<ChatMessageInfo>
            {
                Items = reply.Messages.Select(Map).ToList(),
                NextCursor = string.IsNullOrEmpty(reply.NextCursor) ? null : reply.NextCursor
            };
            await ChatApi.ResolvePlayersAsync(result.Items, token, _profiles);
            return result;
        }

        public UniTask ListenAsync(Action<ChatRoomEventInfo> onEvent, CancellationToken token) =>
            _session.Listen(options => _client.Listen(new Google.Protobuf.WellKnownTypes.Empty(), options),
                value => onEvent(Map(value)), token);

        public async UniTask<MessageReactions[]> GetReactionsAsync(string roomId, string[] messageIds,
            CancellationToken token)
        {
            var request = new P.GetMessagesRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageIds.Add(messageIds);
            var reply = await _session.Call(options => _client.GetReactionsAsync(request, options), token);
            return reply.Items.Select(Map).ToArray();
        }

        public async UniTask SetSeenAsync(string roomId, long seqId, CancellationToken token)
        {
            var request = new P.SetSeenRequest();
            request.RoomId = roomId ?? string.Empty;
            request.SeqId = seqId;
            await _session.Call(options => _client.SetSeenAsync(request, options), token);
        }

        public async UniTask ReportMessageAsync(string roomId, string messageId, string reason, CancellationToken token)
        {
            var request = new P.ReportMessageRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageId = messageId ?? string.Empty;
            request.Reason = reason ?? string.Empty;
            await _session.Call(options => _client.ReportMessageAsync(request, options), token);
        }

        public async UniTask AddReactionAsync(string roomId, string messageId, string reaction, CancellationToken token)
        {
            var request = new P.ReactionRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageId = messageId ?? string.Empty;
            request.Reaction = reaction ?? string.Empty;
            await _session.Call(options => _client.AddReactionAsync(request, options), token);
        }

        public async UniTask RemoveReactionAsync(string roomId, string messageId, string reaction, CancellationToken token)
        {
            var request = new P.ReactionRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageId = messageId ?? string.Empty;
            request.Reaction = reaction ?? string.Empty;
            await _session.Call(options => _client.RemoveReactionAsync(request, options), token);
        }

        public async UniTask<ChatMessageInfo[]> GetMessagesAsync(string roomId, string[] messageIds,
            CancellationToken token)
        {
            var request = new P.GetMessagesRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageIds.Add(messageIds);
            var reply = await _session.Call(options => _client.GetMessagesAsync(request, options), token);
            var result = reply.Messages.Select(Map).ToArray();
            await ChatApi.ResolvePlayersAsync(result, token, _profiles);
            return result;
        }

        public async UniTask<ChatMessageSendResult> SendMessageAsync(string roomId, string content,
            CancellationToken cancellationToken = default, string replyToMsgId = null)
        {
            var request = new P.SendMessageRequest();
            request.RoomId = roomId ?? string.Empty;
            request.Content = content ?? string.Empty;
            request.ContentType = "text";
            if (replyToMsgId != null) request.ReplyToMsgId = replyToMsgId;
            var reply = await _session.Call(options => _client.SendMessageAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask<ChatMessageEditResult> EditMessageAsync(string roomId, string messageId,
            string content, CancellationToken cancellationToken = default)
        {
            var request = new P.EditMessageRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageId = messageId ?? string.Empty;
            request.Content = content ?? string.Empty;
            var reply = await _session.Call(options => _client.EditMessageAsync(request, options), cancellationToken);
            return Map(reply);
        }

        public async UniTask DeleteMessageAsync(string roomId, string messageId,
            CancellationToken cancellationToken = default)
        {
            var request = new P.MessageIdRequest();
            request.RoomId = roomId ?? string.Empty;
            request.MessageId = messageId ?? string.Empty;
            await _session.Call(options => _client.DeleteMessageAsync(request, options), cancellationToken);
        }

        private static ChatMessageInfo Map(P.MessageInfo value) => new ChatMessageInfo
        {
            Id = value.Id,
            RoomId = value.RoomId,
            Type = value.Type,
            ContentType = value.ContentType,
            Content = value.HasContent ? value.Content : null,
            SenderId = value.HasSenderId ? value.SenderId : null,
            SenderName = value.HasSenderName ? value.SenderName : null,
            SentAt = value.SentAt,
            EditedAt = value.HasEditedAt ? value.EditedAt : null,
            Deleted = value.Deleted,
            SeqId = value.SeqId,
            EditVersion = value.EditVersion,
            ReplyToMsgId = value.HasReplyToMsgId ? value.ReplyToMsgId : null,
            MutationSeqId = value.MutationSeqId
        };

        private static ChatRoomInfo Map(P.RoomInfo value) => new ChatRoomInfo
        {
            Id = value.Id,
            Type = value.Type,
            Name = value.Name,
            PeerId = value.HasPeerId ? value.PeerId : null,
            GroupId = value.HasGroupId ? value.GroupId : null,
            Active = value.Active,
            CreatedAt = value.CreatedAt,
            LastActivityAt = value.LastActivityAt,
            LastMessage = value.LastMessage == null ? null : Map(value.LastMessage),
            LastSeenMessageSeqId = value.LastSeenMessageSeqId,
            LastMessageSeqId = value.LastMessageSeqId
        };

        private static ChatRoomEventInfo Map(P.RoomEvent value) => new ChatRoomEventInfo
        {
            Kind = value.Kind,
            Message = value.Message == null ? null : Map(value.Message),
            LastSeqId = value.LastSeqId,
            GroupId = value.GroupId,
            MessageId = value.MessageId,
            ReactionSeqId = value.HasReactionSeqId ? value.ReactionSeqId : null,
            LastReactionMutationSeqId = value.HasLastReactionMutationSeqId ? value.LastReactionMutationSeqId : null,
            LastMessageMutationSeqId = value.HasLastMessageMutationSeqId ? value.LastMessageMutationSeqId : null,
            RoomId = value.RoomId
        };

        private static PlayerReaction Map(P.PlayerReaction value) => new PlayerReaction
        {
            PlayerId = value.PlayerId,
            Reaction = value.Reaction,
            Timestamp = value.Timestamp
        };

        private static MessageReactions Map(P.ReactionGroup value) => new MessageReactions
        {
            MessageId = value.MessageId,
            Reactions = value.Reactions.Select(Map).ToArray()
        };

        private static ChatMessageSendResult Map(P.SendMessageReply value) => new ChatMessageSendResult
        {
            Id = value.Id,
            SentAt = value.SentAt,
            SeqId = value.SeqId,
            ReplyToMsgId = value.HasReplyToMsgId ? value.ReplyToMsgId : null
        };

        private static ChatMessageEditResult Map(P.EditMessageReply value) => new ChatMessageEditResult
        {
            Id = value.Id,
            EditedAt = value.EditedAt,
            MutationSeqId = value.MutationSeqId
        };
    }
}
