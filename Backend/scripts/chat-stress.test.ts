import { createServer, type ServerResponse } from "node:http";
import { spawn } from "node:child_process";
import { test } from "node:test";
import assert from "node:assert/strict";

for (const drop of [false, true]) {
  test(drop ? "missing peer events fail the run" : "signup and direct chat", async () => {
    const streams = new Map<string, ServerResponse>();
    let seq = 1, seen = 0;
    const server = createServer(async (req, res) => {
      let data = "";
      for await (const chunk of req) data += chunk;
      const body = JSON.parse(data || "{}");
      const json = (value: unknown) => res.end(JSON.stringify(value));
      const path = req.url;
      if (path === (drop ? "/token?grant_type=password" : "/signup"))
        return json({ access_token: body.email });
      const id = req.headers.authorization?.split("Bearer ")[1];
      assert.ok(id);
      if (path === "/players/initial") return json({ id });
      if (path === "/chat/events") {
        streams.set(id, res);
        res.writeHead(200, {"Content-Type": "text/event-stream"});
        return res.write('data: {"kind":"subscribed"}\n\n');
      }
      if (path === "/chat/rooms") return json({ items: [] });
      if (path?.startsWith("/chat/rooms/direct/")) {
        if (drop) return json({ id: "r" });
        return res.writeHead(404).end();
      }
      if (path === "/chat/rooms/direct") {
        assert.ok(streams.has(body.playerId));
        return json({ id: "r" });
      }
      if (path === "/chat/rooms/r") return json({ lastSeenMessageSeqId: 0 });
      if (path === "/players/batch" || path === "/chat/rooms/r/reactions/batch") return json([]);
      if (path === "/chat/rooms/r/seen") {
        assert.ok(body.seqId > 0);
        seen++;
        return res.writeHead(204).end();
      }
      assert.equal(path, "/chat/rooms/r/messages");
      if (req.method === "GET") return json({items: [{id:"old", seqId:1, senderId:"other"}]});
      assert.equal(body.contentType, "text");
      assert.equal(body.replyToMsgId, null);
      const message = { ...body, senderId: id, seqId: ++seq, id: String(seq) };
      for (const [player, stream] of streams) {
        if (drop && player !== id) continue;
        stream.write("data: " + JSON.stringify({ kind:"new", roomId:"r", message }) + "\n\n");
      }
      json(message);
    });
    await new Promise<void>(resolve => server.listen(0, "127.0.0.1", resolve));
    try {
      const address = server.address();
      assert.ok(address && typeof address !== "string");
      const url = "http://127.0.0.1:" + address.port;
      const child = spawn(process.execPath, ["chat-stress.ts"], {
        cwd: import.meta.dirname, timeout: 12000, windowsHide: true,
        env: { ...process.env, CHAT_TRANSPORT:"rest", CHAT_AUTH:url, CHAT_API:url, SIGNUP:drop?"0":"1",
          CHAT_PASSWORD:"mock", USERS:"2", MESSAGES:"3", INTERVAL_MS:"10" }
      });
      let output = "";
      child.stdout.on("data", chunk => output += chunk);
      child.stderr.on("data", chunk => output += chunk);
      const code = await new Promise(resolve => child.on("close", resolve));
      assert.equal(code, drop ? 1 : 0, output);
      assert.match(output, /sent: 6/);
      assert.match(output, drop ? /delivered: 0/ : /delivered: 6/);
      if (!drop) assert.ok(seen > 0);
    } finally {
      server.closeAllConnections();
      server.close();
    }
  });
}
