import { test } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { spawn } from "node:child_process";
import * as grpc from "@grpc/grpc-js";
import { Chat, Players } from "./chat-grpc.ts";

for (const drop of [false, true]) {
  test(drop ? "gRPC existing room detects missing deliveries" : "gRPC signup, room creation and peer delivery", async () => {
    const auth = createServer(async (req, res) => {
      assert.equal(req.url, drop ? "/token?grant_type=password" : "/signup");
      let data = "";
      for await (const chunk of req) data += chunk;
      res.end(JSON.stringify({ access_token: JSON.parse(data).email }));
    });
    const server = new grpc.Server();
    const streams = new Map<string, grpc.ServerWritableStream<unknown, unknown>>();
    let seq = 1, seen = 0, batches = 0, reactions = 0;
    function player(call: { metadata: grpc.Metadata }) {
      const token = String(call.metadata.get("authorization")[0]);
      assert.match(token, /^Bearer chat-load-[12]@example.com$/);
      return token.slice(7);
    }
    server.addService(Players.service, {
      InitializePlayer(call, done) { done(null, { id: player(call) }); },
      GetPlayers(call, done) {
        assert.ok(call.request.playerIds.length);
        batches++;
        done(null, {});
      },
    });
    server.addService(Chat.service, {
      Listen(call) {
        streams.set(player(call), call);
        call.write({ kind: "ready", roomId: "old" });
        setTimeout(() => call.write({ kind: "subscribed" }), 40);
      },
      ListRooms(call, done) { done(null, {}); },
      GetDirectRoom(call, done) {
        assert.ok(streams.has(call.request.playerId));
        if (drop) done(null, { id: "r" });
        else done({ code: grpc.status.NOT_FOUND, details: "no room" });
      },
      OpenDirectRoom(call, done) {
        assert.equal(drop, false);
        assert.ok(streams.has(call.request.playerId));
        done(null, { roomId: "r", created: true });
      },
      GetRoom(call, done) {
        assert.equal(call.request.roomId, "r");
        done(null, { id: "r" });
      },
      ListMessages(call, done) {
        assert.equal(call.request.roomId, "r");
        done(null, { messages: [{ id: "old", seqId: 1, senderId: "other" }] });
      },
      GetReactions(call, done) {
        assert.deepEqual(call.request.messageIds, ["old"]);
        reactions++;
        done(null, {});
      },
      SetSeen(call, done) {
        assert.equal(call.request.roomId, "r");
        assert.ok(call.request.seqId > 0);
        seen++;
        done(null, {});
      },
      SendMessage(call, done) {
        const senderId = player(call);
        assert.equal(call.request.roomId, "r");
        assert.equal(call.request.contentType, "text");
        assert.equal(call.request.replyToMsgId, undefined);
        const message = { ...call.request, senderId, seqId: ++seq, id: String(seq) };
        for (const [peer, stream] of streams) {
          if (!drop || peer === senderId) stream.write({ kind: "new", roomId: "r", message });
        }
        done(null, message);
      },
    });
    await new Promise<void>(resolve => auth.listen(0, "127.0.0.1", resolve));
    try {
      const address = auth.address();
      assert.ok(address && typeof address !== "string");
      const port = await new Promise<number>((resolve, reject) =>
        server.bindAsync("127.0.0.1:0", grpc.ServerCredentials.createInsecure(),
          (error, port) => error ? reject(error) : resolve(port)));
      const child = spawn(process.execPath, ["chat-stress.ts"], {
        cwd: import.meta.dirname, timeout: 25000, windowsHide: true,
        env: { ...process.env, CHAT_TRANSPORT: "grpc", CHAT_GRPC: "http://127.0.0.1:" + port,
          CHAT_AUTH: "http://127.0.0.1:" + address.port, CHAT_PREFIX: "chat-load",
          CHAT_PASSWORD: "mock", SIGNUP: drop ? "0" : "1", USERS: "2", MESSAGES: "3", INTERVAL_MS: "10" }
      });
      let output = "";
      child.stdout.on("data", chunk => output += chunk);
      child.stderr.on("data", chunk => output += chunk);
      const code = await new Promise(resolve => child.on("close", resolve));
      assert.equal(code, drop ? 1 : 0, output);
      assert.match(output, /sent: 6/);
      assert.match(output, drop ? /delivered: 0/ : /delivered: 6/);
      assert.equal(reactions, 2);
      assert.ok(batches >= 2);
      if (!drop) assert.ok(seen > 0);
    } finally {
      server.forceShutdown();
      auth.closeAllConnections();
      auth.close();
    }
  });
}
