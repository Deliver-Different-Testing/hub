import { http } from './client';

export interface ChatStatus {
  enabled: boolean;
  url: string | null;
}

export interface ChatMessage {
  id: number;
  sessionId: number;
  sender: 'Visitor' | 'Staff' | 'System';
  senderName: string | null;
  body: string;
  createdAtUtc: string;
}

export interface ChatThread {
  session: { sessionId: number; status: string; createdAtUtc: string };
  messages: ChatMessage[];
  staffAvailable: boolean;
}

export class ChatHttpError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

export const getChatStatus = () => http.get<ChatStatus>('chat/status').then((r) => r.data);

/** Asks Hub for a short-lived token for the chat host. Hub signs it from the user's own session. */
export const mintChatToken = () =>
  http.post<{ token: string; expiresAtUtc: string }>('chat/token').then((r) => r.data);

/** One call to the chat host with the token in the Authorization header (never the URL). */
async function call<T>(base: string, token: string, path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${base}${path}`, {
    ...init,
    headers: { ...init?.headers, Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
  });
  if (!response.ok) {
    let detail = '';
    try {
      detail = ((await response.json()) as { detail?: string }).detail ?? '';
    } catch {
      // Not JSON; the status says enough.
    }
    throw new ChatHttpError(response.status, detail);
  }
  return (await response.json()) as T;
}

export const chatHost = (base: string, token: string) => ({
  start: () => call<ChatThread>(base, token, '/chat/sessions', { method: 'POST' }),
  messages: (sessionId: number, after: number) =>
    call<ChatThread>(base, token, `/chat/sessions/${sessionId}/messages?after=${after}`),
  send: (sessionId: number, body: string) =>
    call<ChatMessage>(base, token, `/chat/sessions/${sessionId}/messages`, { method: 'POST', body: JSON.stringify({ body }) }),
  leave: (sessionId: number) => call<unknown>(base, token, `/chat/sessions/${sessionId}/leave`, { method: 'POST' }),
});
