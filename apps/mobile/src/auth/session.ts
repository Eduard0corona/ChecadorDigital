import type { TokenStore } from './tokenStore';

/** What a successful sign-in or refresh leaves: the access token, when it stops being valid (by `now`), and the refresh token that replaces the last one. */
export interface Tokens {
  accessToken: string;
  expiresAt: number;
  refreshToken: string | undefined;
}

/** The identity host as the session sees it (src/auth/oidc.ts talks to Jornada.Identity; a test gives its own). */
export interface OidcClient {
  /** Code + PKCE in the browser of the system; null when the person closed it without signing in. */
  signIn: () => Promise<Tokens | null>;
  /** A new pair from the refresh token; `SessionExpiredError` when the identity host no longer accepts it. */
  refresh: (refreshToken: string) => Promise<Tokens>;
  /** Revokes the refresh token (and with it the authorization) at the identity host. */
  revoke: (refreshToken: string) => Promise<void>;
}

/** The identity host refused the refresh token (`invalid_grant`: revoked, reused, expired): the session is over. */
export class SessionExpiredError extends Error {
  constructor() {
    super('The refresh token is no longer valid.');
    this.name = 'SessionExpiredError';
  }
}

export type SessionStatus = 'loading' | 'signedOut' | 'signedIn';

/** An access token this close to its expiry is refreshed before it is sent. */
const EXPIRY_MARGIN_MS = 60_000;

/**
 * The session of the app (05 §8.2): the refresh token in the secure store, the access token in memory, and one refresh at a time.
 *
 * A refresh token is good for one use (SEC-026: OpenIddict without reuse leeway revokes the whole authorization when one comes back), so every refresh
 * goes through one promise: concurrent requests whose token expired, or that got a 401, share it, and a 401 to a token that was already replaced takes
 * the new one without refreshing again. The new refresh token is stored before its access token is used. A sign-out during a refresh wins: the refresh
 * that finishes afterwards is discarded and its refresh token revoked.
 */
export class Session {
  #status: SessionStatus = 'loading';
  #access: { token: string; expiresAt: number } | null = null;
  #refreshToken: string | null = null;
  #refreshing: Promise<string | null> | null = null;
  #starting: Promise<void> | null = null;
  // Changes on every sign-in and sign-out, so a refresh started before one of them knows its result no longer belongs to the session.
  #generation = 0;
  readonly #listeners = new Set<() => void>();

  constructor(
    private readonly oidc: OidcClient,
    private readonly store: TokenStore,
    private readonly now: () => number,
  ) {}

  get status(): SessionStatus {
    return this.#status;
  }

  /** Listens to the changes of `status` (for `useSyncExternalStore`); answers the function that stops listening. */
  subscribe = (listener: () => void): (() => void) => {
    this.#listeners.add(listener);
    return () => {
      this.#listeners.delete(listener);
    };
  };

  /** Reads the stored refresh token once: with one, the person is signed in (the access token comes with the first request). */
  start(): Promise<void> {
    this.#starting ??= this.store.read().then(
      (refreshToken) => {
        if (this.#status === 'loading') {
          this.#refreshToken = refreshToken;
          this.#set(refreshToken === null ? 'signedOut' : 'signedIn');
        }
      },
      () => {
        // An unreadable store (a Keychain item from before a restore, for one) is no session.
        if (this.#status === 'loading') {
          this.#set('signedOut');
        }
      },
    );
    return this.#starting;
  }

  /** Signs in with the browser of the system; false when the person closed it. */
  async signIn(): Promise<boolean> {
    const tokens = await this.oidc.signIn();
    if (tokens === null) {
      return false;
    }

    this.#generation += 1;
    if (!(await this.#accept(tokens, this.#generation))) {
      return false;
    }

    this.#set('signedIn');
    return true;
  }

  /** The access token for the next request, refreshed if it expires within a minute; null without a session. */
  async accessToken(): Promise<string | null> {
    if (this.#access !== null && this.#isFresh(this.#access.expiresAt)) {
      return this.#access.token;
    }

    if (this.#refreshToken === null) {
      return null;
    }

    return this.refresh(this.#access?.token ?? null);
  }

  /**
   * A new access token after the API refused `refused` (or because the current one expired): the one that already replaced it, or a refresh shared by
   * every caller. Null when the session ended; a network error goes through as it is, and the session stays.
   */
  refresh(refused: string | null): Promise<string | null> {
    const current = this.#access;
    if (current !== null && current.token !== refused && this.#isFresh(current.expiresAt)) {
      return Promise.resolve(current.token);
    }

    this.#refreshing ??= this.#refresh().finally(() => {
      this.#refreshing = null;
    });
    return this.#refreshing;
  }

  /** Ends the session on this device and revokes it at the identity host (best effort: without network, the local session still ends). */
  async signOut(): Promise<void> {
    const refreshToken = this.#refreshToken;
    await this.#end();
    if (refreshToken !== null) {
      await this.oidc.revoke(refreshToken).catch(() => undefined);
    }
  }

  async #refresh(): Promise<string | null> {
    const refreshToken = this.#refreshToken;
    if (refreshToken === null) {
      return null;
    }

    const generation = this.#generation;
    let tokens: Tokens;
    try {
      tokens = await this.oidc.refresh(refreshToken);
    } catch (error) {
      if (error instanceof SessionExpiredError) {
        if (generation === this.#generation) {
          await this.#end();
        }

        return null;
      }

      throw error;
    }

    return (await this.#accept(tokens, generation)) ? tokens.accessToken : null;
  }

  /**
   * Keeps a new pair if it still belongs to the session of `generation`: OpenIddict rotates the refresh token on every use, and the new one is stored
   * before anything uses the access token. A pair that arrives after a sign-out (or a new sign-in), even while it is being stored, is removed from the
   * store and revoked.
   */
  async #accept(tokens: Tokens, generation: number): Promise<boolean> {
    const refreshToken = tokens.refreshToken ?? this.#refreshToken;
    if (refreshToken === null) {
      throw new Error(
        'The identity host issued no refresh token (the scope offline_access is required).',
      );
    }

    if (generation === this.#generation) {
      await this.store.write(refreshToken);
    }

    if (generation !== this.#generation) {
      if (this.#refreshToken === null) {
        await this.store.clear().catch(() => undefined);
      }

      if (tokens.refreshToken !== undefined) {
        await this.oidc.revoke(tokens.refreshToken).catch(() => undefined);
      }

      return false;
    }

    this.#refreshToken = refreshToken;
    this.#access = { token: tokens.accessToken, expiresAt: tokens.expiresAt };
    return true;
  }

  async #end(): Promise<void> {
    this.#generation += 1;
    this.#access = null;
    this.#refreshToken = null;
    this.#set('signedOut');
    await this.store.clear().catch(() => undefined);
  }

  #isFresh(expiresAt: number): boolean {
    return expiresAt - EXPIRY_MARGIN_MS > this.now();
  }

  #set(status: SessionStatus): void {
    if (this.#status !== status) {
      this.#status = status;
      for (const listener of this.#listeners) {
        listener();
      }
    }
  }
}
