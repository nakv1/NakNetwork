type WebViewHost = {
  postMessage: (msg: unknown) => void;
  addEventListener: (event: string, listener: (e: { data: unknown }) => void) => void;
};

declare global {
  interface Window {
    chrome?: {
      webview?: WebViewHost;
    };
  }
}

type PendingEntry = {
  resolve: (value: unknown) => void;
  reject: (reason: Error) => void;
};

type EventListener = (payload: unknown) => void;

class NetScopeBridge {
  private seq = 1;
  private pending = new Map<string, PendingEntry>();
  private listeners = new Map<string, Set<EventListener>>();
  private initialized = false;

  public get isAvailable(): boolean {
    return Boolean(window.chrome?.webview);
  }

  private ensureInit(): void {
    if (this.initialized || !window.chrome?.webview) return;
    this.initialized = true;

    window.chrome.webview.addEventListener('message', (event) => {
      const msg = typeof event.data === 'string'
        ? JSON.parse(event.data)
        : (event.data as Record<string, unknown>);

      if (msg && msg.type === 'event' && typeof msg.event === 'string') {
        const set = this.listeners.get(msg.event);
        if (set) {
          for (const fn of set) fn(msg.payload);
        }
        return;
      }

      if (msg && typeof msg.id === 'string') {
        const entry = this.pending.get(msg.id);
        if (!entry) return;
        this.pending.delete(msg.id);
        if (msg.ok) {
          entry.resolve(msg.data);
        } else {
          entry.reject(new Error(typeof msg.error === 'string' ? msg.error : 'Ошибка вызова C#-моста'));
        }
      }
    });
  }

  public invoke<T>(action: string, payload: Record<string, unknown> = {}): Promise<T> {
    this.ensureInit();
    return new Promise<T>((resolve, reject) => {
      const host = window.chrome?.webview;
      if (!host) {
        reject(new Error('Мост WebView2 недоступен. Открой интерфейс через NetScope.App.exe.'));
        return;
      }
      const id = `req-${this.seq++}`;
      this.pending.set(id, {
        resolve: (v) => resolve(v as T),
        reject,
      });
      host.postMessage({ id, action, payload });
    });
  }

  public on<T>(eventName: string, handler: (payload: T) => void): () => void {
    this.ensureInit();
    let set = this.listeners.get(eventName);
    if (!set) {
      set = new Set();
      this.listeners.set(eventName, set);
    }
    const wrapped: EventListener = (p) => handler(p as T);
    set.add(wrapped);
    return () => {
      set?.delete(wrapped);
    };
  }
}

export const bridge = new NetScopeBridge();
