import { setTimeout as sleep } from "node:timers/promises";

const env = process.env;
const transport = env.CHAT_TRANSPORT ?? "rest";
if (transport !== "rest" && transport !== "grpc") throw Error("CHAT_TRANSPORT must be rest or grpc");
const grpc = transport === "grpc" ? await import("./chat-grpc.ts") : undefined;
function number(key: string, fallback: number, min = 1) {
  const value = Number(env[key] ?? fallback);
  if (!Number.isSafeInteger(value) || value < min) throw Error(`${key} must be an integer >= ${min}`);
  return value;
}

const users = number("USERS", 2, 2);
const messages = number("MESSAGES", 10);
const interval = number("INTERVAL_MS", 500, 0);
const ramp = number("RAMP_MS", 100, 0);
const api = env.CHAT_API ?? "http://localhost:17778";
const auth = env.CHAT_AUTH ?? "http://localhost:9999";
const signup = env.SIGNUP === "1";
const password = env.CHAT_PASSWORD;
const prefix = env.CHAT_PREFIX ?? "chat-load";
const run = crypto.randomUUID();
const timings = new Map<string, number[]>();
const errors = new Map<string, number>();
const start = performance.now();
let sent = 0, delivered = 0, completed = 0;

function record(operation: string, since: number) {
  if (!timings.has(operation)) timings.set(operation, []);
  timings.get(operation)!.push(performance.now() - since);
}

function fail(error: unknown) {
  const key = error instanceof Error ? error.message : String(error);
  errors.set(key, (errors.get(key) ?? 0) + 1);
}

type Message = { id: string; senderId: string; seqId: number; content: string };
type Room = { id: string; lastMessage?: Message; lastSeenMessageSeqId: number };

class Player {
  index: number;
  token = "";
  rpc?: ReturnType<typeof import("./chat-grpc.ts").grpcPlayer>;
  id = "";
  room = "";
  seen = 0;
  pending = 0;
  saving?: Promise<void>;
  stop = new AbortController();
  stream?: Promise<void>;
  peerLookup?: Promise<void>;
  known = new Set<string>();
  received = new Set<string>();
  expected = new Set<string>();

  constructor(index: number) {
    this.index = index;
  }

  async request<T>(op: string, path: string, body?: object): Promise<T> {
    const since = performance.now();
    const login = op === "auth";
    try {
      if (this.rpc) return await this.rpc.request(op, body ?? {}, this.room);
      if (op === "direct") {
        path += "/" + (body as {playerId: string}).playerId;
        body = undefined;
      }
      const response = await fetch((login ? auth : api) + path, {
        method: body ? "POST" : "GET",
        headers: {
          ...(body && { "Content-Type": "application/json" }),
          ...(!login && { Authorization: "Bearer " + this.token }),
        },
        redirect: "error",
        body: JSON.stringify(body),
        signal: AbortSignal.timeout(15000),
      });
      const text = await response.text();
      if (op === "direct" && response.status === 404) return null as T;
      if (!response.ok) throw Error("HTTP " + response.status);
      return text ? JSON.parse(text) : null;
    } catch (error) {
      throw Error(op + " " + (error as Error).message);
    } finally {
      record(op, since);
    }
  }

  async connect() {
    const email = `${prefix}-${this.index}@example.com`;
    const session = await this.request<{access_token: string}>("auth",
      signup ? "/signup" : "/token?grant_type=password", { email, password });
    if (!session.access_token) throw Error("No access token. Check email confirmation.");
    this.token = session.access_token;
    this.rpc = grpc?.grpcPlayer(this.token);
    this.id = (await this.request<{id: string}>("initial", "/players/initial", {})).id;
    if (!this.id) throw Error("Missing player ID");
    this.known.add(this.id);

    const since = performance.now();
    const timer = setTimeout(() => this.stop.abort(), 15000);
    try {
      if (this.rpc) {
        const ready = Promise.withResolvers<void>();
        let subscribed = false;
        this.stream = this.rpc.listen(this.stop.signal, event => {
          if (event.kind === "subscribed") {
            subscribed = true;
            ready.resolve();
          }
          this.onEvent(event);
        }).catch(error => {
          if (!subscribed) ready.reject(this.stop.signal.aborted ? Error("events subscription timed out") : error);
          else if (!this.stop.signal.aborted) fail(error);
        });
        await ready.promise;
      } else {
        const response = await fetch(api + "/chat/events", {
          headers: { Authorization: "Bearer " + this.token, Accept: "text/event-stream" },
          signal: this.stop.signal,
          redirect: "error",
        });
        if (!response.ok || !response.body || !response.headers.get("content-type")?.includes("text/event-stream"))
          throw Error("events HTTP " + response.status);
        this.stream = this.listen(response.body).catch(error => {
          if (!this.stop.signal.aborted) fail(error);
        });
      }
      record("events open", since);
    } finally {
      clearTimeout(timer);
    }
    const rooms = await this.request<{items: Room[]}>("rooms", "/chat/rooms");
    await this.resolve(rooms.items.map(r => r.lastMessage));
  }

  async listen(body: ReadableStream<Uint8Array>) {
    let buffer = "";
    for await (const chunk of body.pipeThrough(new TextDecoderStream())) {
      const lines = (buffer + chunk).split("\n");
      buffer = lines.pop()!;
      for (const line of lines) {
        if (!line.startsWith("data:")) continue;
        this.onEvent(JSON.parse(line.slice(5)));
      }
    }
    throw Error("events disconnected");
  }

  onEvent(event: { kind: string; roomId: string; message?: Message }) {
    if (event.kind !== "new" || event.roomId !== this.room || !event.message) return;
    const msg: Message = event.message;
    if (msg.senderId === this.id) this.seen = Math.max(this.seen, msg.seqId);
    else {
      this.peerLookup ??= this.resolve([msg]).catch(fail);
      if (this.expected.has(msg.content)) this.received.add(msg.content);
      this.markSeen(msg.seqId);
    }
  }

  markSeen(seq: number) {
    if (seq <= Math.max(this.pending, this.seen)) return;
    this.pending = seq;
    this.saving ??= this.flush().catch(fail).finally(() => { this.saving = undefined });
  }

  async flush() {
    while (this.pending > this.seen) {
      await sleep(250);
      const seqId = this.pending;
      if (seqId > this.seen) {
        await this.request("seen", "/chat/rooms/" + this.room + "/seen", { seqId });
        this.seen = Math.max(this.seen, seqId);
      }
    }
  }

  async resolve(items: (Message | undefined)[]) {
    const playerIds = [...new Set(items.map(m => m?.senderId).filter((id): id is string => !!id && !this.known.has(id)))];
    if (!playerIds.length) return;
    await this.request("players", "/players/batch", { playerIds });
    playerIds.forEach(id => this.known.add(id));
  }

  async open(id: string) {
    this.room = id;
    const path = "/chat/rooms/" + id;
    const room = await this.request<Room>("room", path);
    this.seen = Math.max(this.seen, room.lastSeenMessageSeqId);
    const { items } = await this.request<{items: Message[]}>("history", path + "/messages");
    await this.resolve(items);
    if (items.length) {
      await this.request("reactions", path + "/reactions/batch", { messageIds: items.map(m => m.id) });
      this.markSeen(Math.max(...items.map(m => m.seqId)));
    }
  }

  async send(peer: Player) {
    for (let i = 0; i < messages; i++) {
      if (i) await sleep(interval);
      const content = `load ${run} ${this.index} ${i}`;
      peer.expected.add(content);
      try {
        const result = await this.request<Pick<Message, "id" | "seqId">>("send", "/chat/rooms/" + this.room + "/messages",
          { content, contentType: "text", replyToMsgId: null });
        if (!result?.id || !result.seqId) throw Error("Invalid send response");
        this.seen = Math.max(this.seen, result.seqId);
        sent++;
      } catch (error) {
        peer.expected.delete(content);
        peer.received.delete(content);
        fail(error);
      }
    }
  }
}

async function both(tasks: Promise<void>[]) {
  const results = await Promise.allSettled(tasks);
  const failure = results.find(r => r.status === "rejected");
  if (failure) throw failure.reason;
}

async function pair(index: number) {
  await sleep(index * ramp);
  const a = new Player(index * 2 + 1), b = new Player(index * 2 + 2);
  try {
    await both([a.connect(), b.connect()]);
    const room = await a.request<Room | null>("direct", "/chat/rooms/direct", { playerId: b.id })
      ?? await a.request<Room>("create", "/chat/rooms/direct", { playerId: b.id });
    await both([a.open(room.id), b.open(room.id)]);
    await both([a.send(b), b.send(a)]);
    const deadline = performance.now() + 5000;
    while (performance.now() < deadline &&
      (a.received.size < a.expected.size || b.received.size < b.expected.size)) await sleep(25);
    delivered += a.received.size + b.received.size;
    completed++;
  } catch (error) {
    fail(error);
  } finally {
    a.stop.abort();
    b.stop.abort();
    await Promise.all([a.stream, b.stream, a.saving, b.saving, a.peerLookup, b.peerLookup]);
    a.rpc?.close();
    b.rpc?.close();
  }
}

if (users % 2 || !password) throw Error("Set CHAT_PASSWORD and an even USERS count");
await Promise.all(Array.from({ length: users / 2 }, (_, i) => pair(i)));
const seconds = (performance.now() - start) / 1000;
console.table([...timings].map(([operation, values]) => {
  values.sort((a, b) => a - b);
  const percentile = (p: number) => Math.round(values[Math.ceil(values.length * p) - 1]);
  return { operation, calls: values.length, p50_ms: percentile(.5), p95_ms: percentile(.95), p99_ms: percentile(.99) };
}));
console.log({ transport, completedPairs: completed, planned: users * messages, sent, delivered,
  seconds: +seconds.toFixed(2), sendsPerSecond: +(sent / seconds).toFixed(2) });
if (errors.size) console.error(Object.fromEntries(errors));
if (errors.size || sent !== users * messages || delivered !== sent) process.exitCode = 1;
