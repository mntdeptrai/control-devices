import readline from "node:readline";

const BASE = process.env.MIRROR_API_URL || "http://127.0.0.1:17321";

const TOOLS = [
  {
    name: "pda_status",
    description: "Check MirrorDevices connection status and active PDA serial.",
    inputSchema: { type: "object", properties: {} }
  },
  {
    name: "pda_snapshot",
    description: "Read current PDA UI elements with uid, label, and center coordinates (like browser take_snapshot).",
    inputSchema: { type: "object", properties: {} }
  },
  {
    name: "pda_click",
    description: "Tap an element by uid (from pda_snapshot), text substring, or x/y coordinates.",
    inputSchema: {
      type: "object",
      properties: {
        uid: { type: "integer" },
        text: { type: "string" },
        x: { type: "integer" },
        y: { type: "integer" }
      }
    }
  },
  {
    name: "pda_swipe",
    description: "Swipe from (x1,y1) to (x2,y2) over ms milliseconds.",
    inputSchema: {
      type: "object",
      required: ["x1", "y1", "x2", "y2"],
      properties: {
        x1: { type: "integer" },
        y1: { type: "integer" },
        x2: { type: "integer" },
        y2: { type: "integer" },
        ms: { type: "integer" }
      }
    }
  },
  {
    name: "pda_type",
    description: "Type text into the focused field on the PDA.",
    inputSchema: {
      type: "object",
      required: ["text"],
      properties: { text: { type: "string" } }
    }
  },
  {
    name: "pda_key",
    description: "Press a hardware/navigation key: back, home, enter, backspace, recents, power, vol_up, vol_down, tab.",
    inputSchema: {
      type: "object",
      required: ["key"],
      properties: { key: { type: "string" } }
    }
  },
  {
    name: "pda_launch",
    description: "Launch an Android app on the PDA by package name.",
    inputSchema: {
      type: "object",
      required: ["package"],
      properties: { package: { type: "string" } }
    }
  },
  {
    name: "pda_batch",
    description: "Execute multiple PDA steps (click, swipe, key, type, wait) in a single fast call.",
    inputSchema: {
      type: "object",
      required: ["steps"],
      properties: {
        steps: {
          type: "array",
          items: { type: "object" }
        }
      }
    }
  }
];

async function callApi(path, method = "GET", body = null) {
  const res = await fetch(`${BASE}${path}`, {
    method,
    headers: body ? { "Content-Type": "application/json" } : undefined,
    body: body ? JSON.stringify(body) : undefined
  });
  return await res.json();
}

async function handleToolCall(name, args = {}) {
  switch (name) {
    case "pda_status": return await callApi("/status");
    case "pda_snapshot": return await callApi("/snapshot");
    case "pda_click": return await callApi("/click", "POST", args);
    case "pda_swipe": return await callApi("/swipe", "POST", args);
    case "pda_type": return await callApi("/type", "POST", args);
    case "pda_key": return await callApi("/key", "POST", args);
    case "pda_launch": return await callApi("/launch", "POST", args);
    case "pda_batch": return await callApi("/batch", "POST", args);
    default: throw new Error(`Unknown tool: ${name}`);
  }
}

function send(msg) {
  process.stdout.write(`${JSON.stringify(msg)}\n`);
}

const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
rl.on("line", async (line) => {
  if (!line.trim()) return;
  let req;
  try {
    req = JSON.parse(line);
  } catch {
    return;
  }
  const { id, method, params } = req;
  if (id === undefined) return;
  try {
    if (method === "initialize") {
      send({
        jsonrpc: "2.0",
        id,
        result: {
          protocolVersion: "2024-11-05",
          capabilities: { tools: {} },
          serverInfo: { name: "mirrordevices-pda", version: "1.0.0" }
        }
      });
    } else if (method === "tools/list") {
      send({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
    } else if (method === "tools/call") {
      const data = await handleToolCall(params.name, params.arguments);
      send({
        jsonrpc: "2.0",
        id,
        result: { content: [{ type: "text", text: JSON.stringify(data) }] }
      });
    } else {
      send({ jsonrpc: "2.0", id, result: {} });
    }
  } catch (err) {
    send({
      jsonrpc: "2.0",
      id,
      result: { isError: true, content: [{ type: "text", text: String(err.message || err) }] }
    });
  }
});
