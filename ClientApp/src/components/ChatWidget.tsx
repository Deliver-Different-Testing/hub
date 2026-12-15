import { useCallback, useEffect, useRef, useState, type SubmitEvent } from 'react';
import { ActionIcon, Alert, Button, Group, Loader, Paper, Text, Tooltip, Transition } from '@mantine/core';
import { MessageCircle, Send, X } from 'lucide-react';
import { chatHost, ChatHttpError, getChatStatus, mintChatToken, type ChatMessage, type ChatThread } from '../api/chat';
import Icon from './Icon';
import assistant from './AssistantWidget.module.css';
import classes from './ChatWidget.module.css';

const MAX_CHARS = 2000;
const POLL_MS = 3000;
const MAX_BACKOFF_MS = 30000;
const RENEW_BEFORE_MS = 60000;

type Connection = 'idle' | 'connecting' | 'live' | 'offline';

/**
 * Live chat with DFRNT staff. Hidden unless Hub reports it's switched on. Each connection asks Hub for a short-lived token,
 * then calls the chat host with it in the Authorization header; new messages arrive by polling (every few seconds, and not
 * while the tab is hidden), so there is no socket to keep alive and no token in a URL.
 */
export default function ChatWidget() {
  const [base, setBase] = useState<string | null>(null);
  const [opened, setOpened] = useState(false);
  const [sessionId, setSessionId] = useState<number | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [closed, setClosed] = useState(false);
  const [staffAvailable, setStaffAvailable] = useState<boolean | null>(null);
  const [connection, setConnection] = useState<Connection>('idle');
  const [draft, setDraft] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const token = useRef<{ value: string; expires: number } | null>(null);
  const lastId = useRef(0);
  const bottom = useRef<HTMLDivElement>(null);
  const input = useRef<HTMLTextAreaElement>(null);

  useEffect(() => {
    let live = true;
    void getChatStatus()
      .then((s) => live && setBase(s.enabled ? s.url : null))
      .catch(() => undefined);
    return () => {
      live = false;
    };
  }, []);

  useEffect(() => bottom.current?.scrollIntoView({ block: 'end' }), [messages]);
  useEffect(() => {
    if (opened) input.current?.focus();
  }, [opened]);

  const host = useCallback(async () => {
    if (!base) throw new Error('Live chat is not available.');
    if (!token.current || token.current.expires - Date.now() < RENEW_BEFORE_MS) {
      const minted = await mintChatToken();
      token.current = { value: minted.token, expires: Date.parse(minted.expiresAtUtc) };
    }
    return chatHost(base, token.current.value);
  }, [base]);

  // A rejected token (expired between polls, or the clocks drift) is replaced once; anything else is the caller's.
  const withHost = useCallback(
    async <T,>(work: (h: ReturnType<typeof chatHost>) => Promise<T>): Promise<T> => {
      try {
        return await work(await host());
      } catch (e) {
        if (e instanceof ChatHttpError && e.status === 401) {
          token.current = null;
          return work(await host());
        }
        throw e;
      }
    },
    [host],
  );

  const apply = useCallback((thread: ChatThread) => {
    setSessionId(thread.session.sessionId);
    setStaffAvailable(thread.staffAvailable);
    setClosed(thread.session.status === 'Closed');
    if (thread.messages.length > 0) {
      lastId.current = Math.max(lastId.current, ...thread.messages.map((m) => m.id));
      setMessages((current) => {
        const seen = new Set(current.map((m) => m.id));
        return [...current, ...thread.messages.filter((m) => !seen.has(m.id))];
      });
    }
  }, []);

  const start = useCallback(async () => {
    setConnection('connecting');
    setError(null);
    setMessages([]);
    lastId.current = 0;
    try {
      apply(await withHost((h) => h.start()));
      setConnection('live');
    } catch {
      setConnection('offline');
      setError("Live chat couldn't connect. Try again in a moment.");
    }
  }, [apply, withHost]);

  const open = () => {
    setOpened(true);
    if (sessionId === null && connection !== 'connecting') void start();
  };

  // Poll while the panel is open and the chat is running. Backs off while offline.
  useEffect(() => {
    if (!opened || sessionId === null || closed) return;
    const poll: { ms: number; stopped: boolean; timer?: ReturnType<typeof setTimeout> } = { ms: POLL_MS, stopped: false };
    const tick = async () => {
      if (poll.stopped) return;
      if (!document.hidden) {
        try {
          apply(await withHost((h) => h.messages(sessionId, lastId.current)));
          setConnection('live');
          poll.ms = POLL_MS;
        } catch {
          setConnection('offline');
          poll.ms = Math.min(poll.ms * 2, MAX_BACKOFF_MS);
        }
      }
      if (!poll.stopped) poll.timer = setTimeout(() => void tick(), poll.ms);
    };
    poll.timer = setTimeout(() => void tick(), poll.ms);
    return () => {
      poll.stopped = true;
      clearTimeout(poll.timer);
    };
  }, [opened, sessionId, closed, apply, withHost]);

  if (!base) return null;

  const send = async () => {
    const body = draft.trim();
    if (!body || busy || sessionId === null || closed) return;
    setBusy(true);
    setError(null);
    try {
      const posted = await withHost((h) => h.send(sessionId, body));
      setDraft('');
      lastId.current = Math.max(lastId.current, posted.id);
      setMessages((current) => (current.some((m) => m.id === posted.id) ? current : [...current, posted]));
    } catch (e) {
      setError(
        e instanceof ChatHttpError && e.status === 429
          ? "You're sending messages too quickly. Wait a moment."
          : e instanceof ChatHttpError && e.status === 409
            ? 'This chat has ended.'
            : "Your message didn't send. It's still in the box; try again.",
      );
      if (e instanceof ChatHttpError && e.status === 409) setClosed(true);
    } finally {
      setBusy(false);
    }
  };

  const endChat = async () => {
    if (sessionId === null) return;
    try {
      await withHost((h) => h.leave(sessionId));
      setClosed(true);
    } catch {
      setError("Couldn't end the chat. Try again.");
    }
  };

  const newChat = () => {
    setSessionId(null);
    setClosed(false);
    void start();
  };

  const submit = (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    void send();
  };

  // The status region is separate from the message log, so a connection change doesn't read out as a chat message.
  const statusText =
    connection === 'connecting'
      ? 'Connecting…'
      : connection === 'offline'
        ? 'Connection lost. Trying again…'
        : closed
          ? 'This chat has ended.'
          : staffAvailable === false && messages.length > 0 && !messages.some((m) => m.sender === 'Staff')
            ? "No one is online right now. Leave your message and we'll reply here or by email."
            : '';

  return (
    <>
      {!opened && (
        <Tooltip label="Chat with DFRNT" position="left">
          <ActionIcon className={classes.launcher} onClick={open} aria-label="Chat with DFRNT" variant="default" radius="xl" size={56}>
            <Icon icon={MessageCircle} size={26} />
          </ActionIcon>
        </Tooltip>
      )}

      <Transition mounted={opened} transition="slide-up" duration={200}>
        {(styles) => (
          <Paper
            className={`${assistant.panel} ${classes.panelChat}`}
            style={styles}
            shadow="xl"
            radius="lg"
            role="dialog"
            aria-label="Chat with DFRNT"
            onKeyDown={(e) => e.key === 'Escape' && setOpened(false)}
          >
            <Group className={assistant.header} gap="xs" px="md" py="sm" wrap="nowrap">
              <Icon icon={MessageCircle} size={20} />
              <Text fw={700} size="sm" style={{ flex: 1 }}>
                Chat with DFRNT
              </Text>
              {sessionId !== null && !closed && (
                <Button variant="subtle" color="gray" size="compact-xs" onClick={() => void endChat()}>
                  End chat
                </Button>
              )}
              <ActionIcon variant="subtle" color="gray" onClick={() => setOpened(false)} aria-label="Close chat">
                <Icon icon={X} size={18} />
              </ActionIcon>
            </Group>

            <div className={assistant.viewport} role="log" aria-label="Chat messages" aria-live="polite">
              {messages.length === 0 && connection === 'live' && (
                <Text size="sm" c="dimmed">
                  Ask us anything about your account. A person from DFRNT will reply here.
                </Text>
              )}
              {messages.map((m) =>
                m.sender === 'System' ? (
                  <Text key={m.id} size="xs" c="dimmed" ta="center">
                    {m.body}
                  </Text>
                ) : (
                  <div key={m.id} className={`${assistant.msg} ${m.sender === 'Visitor' ? assistant.user : assistant.assistant}`}>
                    {m.sender === 'Staff' && m.senderName && (
                      <Text size="xs" c="dimmed">
                        {m.senderName}
                      </Text>
                    )}
                    <span style={{ whiteSpace: 'pre-wrap' }}>{m.body}</span>
                  </div>
                ),
              )}
              <div ref={bottom} />
            </div>

            <div role="status" style={{ minHeight: 24, padding: '0 16px' }}>
              {connection === 'connecting' && <Loader size="xs" type="dots" />}
              {statusText && (
                <Text size="xs" c="dimmed">
                  {statusText}
                </Text>
              )}
            </div>
            {error && (
              <Alert color="red" role="alert" p="xs" mx="md" mb="xs">
                {error}
              </Alert>
            )}

            {closed ? (
              <Group p="md" justify="center">
                <Button variant="light" onClick={newChat}>
                  Start a new chat
                </Button>
              </Group>
            ) : (
              <form className={assistant.composer} onSubmit={submit}>
                <textarea
                  ref={input}
                  className={assistant.input}
                  aria-label="Your message"
                  placeholder="Write a message…"
                  rows={1}
                  maxLength={MAX_CHARS}
                  value={draft}
                  disabled={sessionId === null}
                  onChange={(e) => setDraft(e.currentTarget.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' && !e.shiftKey) {
                      e.preventDefault();
                      void send();
                    }
                  }}
                />
                <ActionIcon type="submit" variant="filled" size="lg" aria-label="Send" disabled={!draft.trim() || busy || sessionId === null}>
                  <Icon icon={Send} size={18} />
                </ActionIcon>
              </form>
            )}
          </Paper>
        )}
      </Transition>
    </>
  );
}
