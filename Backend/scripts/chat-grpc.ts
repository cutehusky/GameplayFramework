import * as grpc from "@grpc/grpc-js";
import { loadSync } from "@grpc/proto-loader";
import { join } from "node:path";

const schema = loadSync(["Players", "Chat"].map(name =>
  join(import.meta.dirname, "../GrcpAPI", name, "Dtos", name.toLowerCase() + ".proto")),
  { longs: Number, defaults: true });
const gameplay = grpc.loadPackageDefinition(schema).gameplay as {
  players: { Players: grpc.ServiceClientConstructor };
  chat: { Chat: grpc.ServiceClientConstructor };
};
export const { Players } = gameplay.players;
export const { Chat } = gameplay.chat;

export function grpcPlayer(token: string) {
  const url = new URL(process.env.CHAT_GRPC ?? "http://localhost:17779");
  if (!["http:", "https:"].includes(url.protocol) || url.pathname !== "/")
    throw Error("CHAT_GRPC must be an HTTP or HTTPS origin");
  const tls = url.protocol === "https:";
  const target = url.host + (url.port ? "" : tls ? ":443" : ":80");
  const credentials = tls ? grpc.credentials.createSsl() : grpc.credentials.createInsecure();
  const chat = new Chat(target, credentials, { "grpc.use_local_subchannel_pool": 1 });
  const players = new Players(target, credentials, { channelOverride: chat.getChannel() });
  const metadata = new grpc.Metadata();
  metadata.set("authorization", "Bearer " + token);

  function call(client: grpc.Client, method: string, body: object): Promise<any> {
    return new Promise((resolve, reject) => {
      client[method](body, metadata, { deadline: Date.now() + 15000 },
        (error: grpc.ServiceError | null, reply: unknown) => {
          if (method === "GetDirectRoom" && error?.code === grpc.status.NOT_FOUND) resolve(null);
          else if (error) reject(error);
          else resolve(reply);
        });
    });
  }

  return {
    close: () => chat.close(),
    async request(op: string, body: object, roomId: string) {
      switch (op) {
        case "initial": return call(players, "InitializePlayer", {});
        case "players": return call(players, "GetPlayers", body);
        case "rooms": return { items: (await call(chat, "ListRooms", {})).rooms };
        case "direct": return call(chat, "GetDirectRoom", body);
        case "create": return { id: (await call(chat, "OpenDirectRoom", body)).roomId };
        case "room": return call(chat, "GetRoom", { roomId });
        case "history": return { items: (await call(chat, "ListMessages", { roomId })).messages };
        case "reactions": return call(chat, "GetReactions", { roomId, ...body });
        case "seen": return call(chat, "SetSeen", { roomId, ...body });
        case "send": return call(chat, "SendMessage", { roomId, ...body });
        default: throw Error("Unknown operation " + op);
      }
    },
    async listen(signal: AbortSignal, onEvent: (event: any) => void) {
      const stream = chat.Listen({}, metadata);
      const cancel = () => stream.cancel();
      signal.addEventListener("abort", cancel, { once: true });
      try {
        for await (const event of stream) onEvent(event);
        throw Error("events disconnected");
      } finally {
        signal.removeEventListener("abort", cancel);
        cancel();
      }
    },
  };
}
