import { fireEvent, screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { antiforgeryHandler } from '../test/handlers';
import { server } from '../test/server';
import { renderWithProviders } from '../test/utils';
import ChatWidget from './ChatWidget';

const host = 'https://chat.example.com';
const enabled = http.get('/api/chat/status', () => HttpResponse.json({ enabled: true, url: host }));
const minted = () =>
  http.post('/api/chat/token', () => HttpResponse.json({ token: 'tok', expiresAtUtc: new Date(Date.now() + 5 * 60_000).toISOString() }));
const thread = (messages: object[] = [], status = 'Waiting') => ({
  session: { sessionId: 9, status, createdAtUtc: '2026-12-15T00:00:00Z' },
  messages,
  staffAvailable: true,
});

describe('ChatWidget', () => {
  it('stays hidden when live chat is switched off', async () => {
    server.use(http.get('/api/chat/status', () => HttpResponse.json({ enabled: false, url: null })));
    renderWithProviders(<ChatWidget />);

    await waitFor(() => expect(screen.queryByRole('button', { name: /chat with dfrnt/i })).not.toBeInTheDocument());
  });

  it('opens a session with the minted token in the header, then sends a message', async () => {
    let auth: string | null = null;
    let sent: unknown;
    server.use(
      enabled,
      antiforgeryHandler(),
      minted(),
      http.post(`${host}/chat/sessions`, ({ request }) => {
        auth = request.headers.get('Authorization');
        return HttpResponse.json(thread());
      }),
      http.get(`${host}/chat/sessions/9/messages`, () => HttpResponse.json(thread())),
      http.post(`${host}/chat/sessions/9/messages`, async ({ request }) => {
        sent = await request.json();
        return HttpResponse.json({ id: 1, sessionId: 9, sender: 'Visitor', senderName: 'Pat', body: 'Where is my job?', createdAtUtc: '2026-12-15T00:00:01Z' });
      }),
    );
    renderWithProviders(<ChatWidget />);

    fireEvent.click(await screen.findByRole('button', { name: /chat with dfrnt/i }));
    const box = await screen.findByRole('textbox', { name: /your message/i });
    await waitFor(() => expect(auth).toBe('Bearer tok'));
    fireEvent.change(box, { target: { value: 'Where is my job?' } });
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    expect(await screen.findByText('Where is my job?')).toBeInTheDocument();
    expect(sent).toEqual({ body: 'Where is my job?' });
  });

  const msg = (id: number, sender: string, body: string, senderName: string | null = null) => ({
    id, sessionId: 9, sender, senderName, body, createdAtUtc: "2026-12-15T00:00:01Z",
  });

  async function openWith(...handlers: Parameters<typeof server.use>) {
    server.use(...handlers, enabled, antiforgeryHandler(), minted());
    renderWithProviders(<ChatWidget />);
    fireEvent.click(await screen.findByRole("button", { name: /chat with dfrnt/i }));
  }

  const type = async (text: string) => {
    fireEvent.change(await screen.findByRole("textbox", { name: /your message/i }), { target: { value: text } });
    await waitFor(() => expect(screen.getByRole("button", { name: "Send" })).toBeEnabled());
    fireEvent.click(screen.getByRole("button", { name: "Send" }));
  };

  it("says so when it cannot connect", async () => {
    await openWith(http.post(`${host}/chat/sessions`, () => HttpResponse.json({ detail: "down" }, { status: 500 })));

    expect(await screen.findByRole("alert")).toHaveTextContent(/couldn.t connect/i);
  });

  it("replaces a rejected token once and carries on", async () => {
    let mints = 0;
    let calls = 0;
    await openWith(
      http.post("/api/chat/token", () => {
        mints += 1;
        return HttpResponse.json({ token: `tok${mints}`, expiresAtUtc: new Date(Date.now() + 300_000).toISOString() });
      }),
      http.post(`${host}/chat/sessions`, () => (++calls === 1 ? new HttpResponse(null, { status: 401 }) : HttpResponse.json(thread([msg(1, "System", "Hello")])))),
    );

    expect(await screen.findByText("Hello")).toBeInTheDocument();
    expect(mints).toBe(2);
  });

  it("ends the chat and offers a new one", async () => {
    let starts = 0;
    await openWith(
      http.post(`${host}/chat/sessions`, () => HttpResponse.json(thread(starts++ < 0 ? [msg(0, "System", "x")] : []))),
      http.post(`${host}/chat/sessions/9/leave`, () => HttpResponse.json({})),
    );

    fireEvent.click(await screen.findByRole("button", { name: "End chat" }));
    expect(await screen.findByText(/this chat has ended/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Start a new chat" }));

    await waitFor(() => expect(starts).toBe(2));
  });

  it("reports a failure to end the chat", async () => {
    await openWith(
      http.post(`${host}/chat/sessions`, () => HttpResponse.json(thread())),
      http.post(`${host}/chat/sessions/9/leave`, () => new HttpResponse(null, { status: 500 })),
    );

    fireEvent.click(await screen.findByRole("button", { name: "End chat" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/couldn.t end the chat/i);
  });

  it.each([
    [429, /too quickly/i],
    [409, /has ended/i],
    [500, /didn.t send/i],
  ])("explains a %i when sending", async (status, text) => {
    await openWith(
      http.post(`${host}/chat/sessions`, () => HttpResponse.json(thread())),
      http.post(`${host}/chat/sessions/9/messages`, () => new HttpResponse(null, { status })),
    );

    await type("Hi");

    expect(await screen.findByRole("alert")).toHaveTextContent(text);
  });

  it("tells a visitor when nobody is online", async () => {
    await openWith(
      http.post(`${host}/chat/sessions`, () => HttpResponse.json({ ...thread([msg(1, "Visitor", "Hi")]), staffAvailable: false })),
    );

    expect(await screen.findByText(/no one is online/i)).toBeInTheDocument();
  });

  it("sends on Enter and shows a staff reply that arrives by polling", async () => {
    let polls = 0;
    await openWith(
      http.post(`${host}/chat/sessions`, () => HttpResponse.json(thread())),
      http.get(`${host}/chat/sessions/9/messages`, () => HttpResponse.json(thread(++polls > 0 ? [msg(2, "Staff", "On it", "Ann")] : []))),
      http.post(`${host}/chat/sessions/9/messages`, () => HttpResponse.json(msg(1, "Visitor", "Hello?"))),
    );

    const box = await screen.findByRole("textbox", { name: /your message/i });
    fireEvent.change(box, { target: { value: "Hello?" } });
    fireEvent.keyDown(box, { key: "Enter" });

    expect(await screen.findByText("Hello?")).toBeInTheDocument();
    expect(await screen.findByText("On it", {}, { timeout: 6000 })).toBeInTheDocument();
    expect(screen.getByText("Ann")).toBeInTheDocument();
  }, 10000);

  it("closes the panel from its close button", async () => {
    await openWith(http.post(`${host}/chat/sessions`, () => HttpResponse.json(thread())));

    fireEvent.click(await screen.findByRole("button", { name: "Close chat" }));

    expect(await screen.findByRole("button", { name: /chat with dfrnt/i })).toBeInTheDocument();
  });
});
