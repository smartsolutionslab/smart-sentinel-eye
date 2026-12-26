import {
  createLayoutHubClient,
  type LayoutHubCallbacks,
  type LayoutHubConnectionState,
  type LayoutHubHandle,
} from '@smart-sentinel-eye/shared/realtime/layoutHub';

type HubFrames = Omit<LayoutHubCallbacks, 'onStateChange' | 'onReconnected'>;

export interface LayoutHubSubscriber extends HubFrames {
  accessTokenFactory: () => string | Promise<string>;
  onStateChange?: (state: LayoutHubConnectionState) => void;
  /** Once per connect, and once on joining a connection that is already up: frames from before then were missed. */
  onConnected?: (recovered: boolean) => void;
}

interface OpenHub {
  subscribers: Set<LayoutHubSubscriber>;
  state: LayoutHubConnectionState | undefined;
  close: () => void;
}

let open: OpenHub | undefined;

const openHub = (): OpenHub => {
  const subscribers = new Set<LayoutHubSubscriber>();
  const each = (notify: (subscriber: LayoutHubSubscriber) => void) => [...subscribers].forEach(notify);

  const hub: LayoutHubHandle = createLayoutHubClient(
    { accessTokenFactory: () => [...subscribers][0]?.accessTokenFactory() ?? '' },
    {
      onPublished: (message) => each((subscriber) => subscriber.onPublished?.(message)),
      onArchived: (message) => each((subscriber) => subscriber.onArchived?.(message)),
      onOverlayPublished: (message) => each((subscriber) => subscriber.onOverlayPublished?.(message)),
      onOverlayArchived: (message) => each((subscriber) => subscriber.onOverlayArchived?.(message)),
      onResolvedOverlayTextChanged: (message) =>
        each((subscriber) => subscriber.onResolvedOverlayTextChanged?.(message)),
      onOverlayHighlightChanged: (message) => each((subscriber) => subscriber.onOverlayHighlightChanged?.(message)),
      onWallSceneChanged: (message) => each((subscriber) => subscriber.onWallSceneChanged?.(message)),
      onStateChange: (state) => {
        // A first connect that follows a failure is reported through `onReconnected` instead.
        const firstConnect = state === 'connected' && (opened.state === undefined || opened.state === 'connecting');
        opened.state = state;
        each((subscriber) => subscriber.onStateChange?.(state));
        if (firstConnect) each((subscriber) => subscriber.onConnected?.(false));
      },
      onReconnected: () => each((subscriber) => subscriber.onConnected?.(true)),
    },
  );

  // A tick's delay lets StrictMode's double mount cancel the start before SignalR begins negotiating.
  let started = false;
  const startTimer = setTimeout(() => {
    started = true;
    void hub.start();
  }, 0);

  const opened: OpenHub = {
    subscribers,
    state: undefined,
    close: () => {
      clearTimeout(startTimer);
      if (started) void hub.stop().catch(() => undefined);
    },
  };
  return opened;
};

/** Joins the page's one hub connection, opening it for the first subscriber and closing it after the last. */
export const subscribeToLayoutHub = (subscriber: LayoutHubSubscriber): (() => void) => {
  const joined = (open ??= openHub());
  joined.subscribers.add(subscriber);

  if (joined.state !== undefined) subscriber.onStateChange?.(joined.state);
  if (joined.state === 'connected') subscriber.onConnected?.(false);

  return () => {
    joined.subscribers.delete(subscriber);
    if (joined.subscribers.size > 0) return;
    joined.close();
    if (open === joined) open = undefined;
  };
};
