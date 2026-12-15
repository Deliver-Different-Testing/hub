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
});
