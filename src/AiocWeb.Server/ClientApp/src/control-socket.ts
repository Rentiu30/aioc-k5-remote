// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import type { ClientCommand } from './protocol.js';

/**
 * The /ws/control connection: reconnects with a 1..10 s back-off, and sends the browser to /login when the
 * session is gone (a WebSocket handshake cannot report its HTTP status, so a failed attempt asks /api/session).
 */

export type SocketStatus = 'connecting' | 'open' | 'closed';

const MIN_BACKOFF_MS = 1000;
const MAX_BACKOFF_MS = 10000;

export class ControlSocket {
  private socket: WebSocket | null = null;
  private backoff = MIN_BACKOFF_MS;
  private retryTimer: number | undefined;

  constructor(
    private readonly onMessage: (message: unknown) => void,
    private readonly onStatus: (status: SocketStatus) => void,
  ) {}

  /** Whether a message can be sent now. */
  get isOpen(): boolean {
    return this.socket?.readyState === WebSocket.OPEN;
  }

  connect(): void {
    window.clearTimeout(this.retryTimer);
    this.onStatus('connecting');
    const socket = new WebSocket(`wss://${location.host}/ws/control`);
    this.socket = socket;
    let opened = false;

    socket.onopen = () => {
      opened = true;
      this.backoff = MIN_BACKOFF_MS;
      this.onStatus('open');
    };
    socket.onmessage = (event: MessageEvent) => {
      if (typeof event.data !== 'string') {
        return;
      }
      try {
        this.onMessage(JSON.parse(event.data));
      } catch {
        // A malformed message is ignored.
      }
    };
    socket.onclose = () => {
      if (this.socket !== socket) {
        return;
      }
      this.socket = null;
      this.onStatus('closed');
      void this.scheduleReconnect(opened);
    };
  }

  /** Send a command; returns false when the socket is not open. */
  send(command: ClientCommand): boolean {
    if (this.socket === null || this.socket.readyState !== WebSocket.OPEN) {
      return false;
    }
    this.socket.send(JSON.stringify(command));
    return true;
  }

  private async scheduleReconnect(wasOpen: boolean): Promise<void> {
    if (!wasOpen && (await sessionExpired())) {
      location.href = '/login';
      return;
    }
    const delay = this.backoff;
    this.backoff = Math.min(this.backoff * 2, MAX_BACKOFF_MS);
    this.retryTimer = window.setTimeout(() => this.connect(), delay);
  }
}

/** True when the server answers /api/session with 401. */
export async function sessionExpired(): Promise<boolean> {
  try {
    const response = await fetch('/api/session', { credentials: 'same-origin' });
    return response.status === 401;
  } catch {
    return false;
  }
}
