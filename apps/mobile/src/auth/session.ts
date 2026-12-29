import type { TokenStore } from './tokenStore';

/** What a successful sign-in or refresh leaves: the access token, when it stops being valid (by `now`), and the refresh token that replaces the last one. */
export interface Tokens {
  accessToken: string;
  expiresAt: number;
  refreshToken: string | undefined;
}

/** The identity host as the session sees it (src/auth/oidc.ts talks to Jornada.Identity; a test gives its own). */
export interface OidcClient {
  /**
   * Code + PKCE in the browser of the system; null when the person closed it without signing in. A `loginHint` goes to the authorization as
   * `login_hint` (the activation of an account sends `activation:{ticket}`, 9d-3).
   */
  signIn: (loginHint?: string) => Promise<Tokens | null>;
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
 * the new one without refreshing again. The new refresh token is stored before its access token is used, and kept in memory when the store fails (the
 * old one is already spent). A sign-out during a refresh wins: the refresh that finishes afterwards is discarded and its refresh token revoked.
 */
export class Session {
  #status: SessionStatus = 'loading';
  #access: { token: string; expiresAt: number } | null = null;
  #refreshToken: string | null = null;
  #refreshing: Promise<string | null> | null = null;
  #starting: Promise<void> | null = null;
  // The writes and the removals of the store, one at a time and in order (#save, #end).
  #storing: Promise<void> = Promise.resolve();
  // The refresh token in memory is not in the store yet (its write failed): it is written again on the next use of the session.
  #unsaved = false;
  // Changes on every sign-in and sign-out, so a refresh started before one of them knows its result no longer belongs to the session.
  #generation = 0;
  // The epoch of the session the screens show (recommendation of the authorized assistant of Eduardo, comment 8166798332): it changes before a new
  // authentication is admitted, when the session ends and when the server says another identity (`restart`), never when the token only rotates. Its
  // listeners hear it even when the status stays `signedIn` (one person after another without a sign-out in between).
  #epoch = 0;
  readonly #listeners = new Set<() => void>();

  constructor(
    private readonly oidc: OidcClient,
    private readonly store: TokenStore,
    private readonly now: () => number,
  ) {}

  get status(): SessionStatus {
    return this.#status;
  }

  /** The epoch in force: everything the screens read, cache included, belongs to one epoch. */
  get epoch(): number {
    return this.#epoch;
  }

  /**
   * Starts another epoch of the same tokens: the server said another identity than the one this epoch began with (`GET /me/session`), so nothing read
   * before is shown and who the session is gets read again.
   */
  restart(): void {
    this.#nextEpoch();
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

  /** Signs in with the browser of the system, with the `login_hint` of an activation when there is one; false when the person closed it. */
  async signIn(loginHint?: string): Promise<boolean> {
    const tokens = await this.oidc.signIn(loginHint);
    if (tokens === null) {
      return false;
    }

    this.#generation += 1;
    // Before the new authentication is admitted: whatever the screens of the session before read is no longer theirs to show.
    this.#nextEpoch();
    if (!(await this.#accept(tokens, this.#generation))) {
      return false;
    }

    this.#set('signedIn');
    return true;
  }

  /** The access token for the next request, refreshed if it expires within a minute; null without a session. */
  async accessToken(): Promise<string | null> {
    if (this.#unsaved) {
      await this.#save();
    }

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
   * Keeps a new pair if it still belongs to the session of `generation`. OpenIddict rotates the refresh token on every use, so the old one is already
   * spent when the new one arrives: the new one is kept in memory before anything else and stored before its access token is used, and a failed write
   * never discards it (#save). A pair that arrives after a sign-out (or a new sign-in), even while it is being stored, is revoked.
   */
  async #accept(tokens: Tokens, generation: number): Promise<boolean> {
    const refreshToken = tokens.refreshToken ?? this.#refreshToken;
    if (refreshToken === null) {
      throw new Error(
        'The identity host issued no refresh token (the scope offline_access is required).',
      );
    }

    if (generation === this.#generation) {
      this.#refreshToken = refreshToken;
      this.#access = { token: tokens.accessToken, expiresAt: tokens.expiresAt };
      await this.#save();
    }

    if (generation !== this.#generation) {
      // #end already removed it from memory and, after any write in flight, from the store.
      if (tokens.refreshToken !== undefined) {
        await this.oidc.revoke(tokens.refreshToken).catch(() => undefined);
      }

      return false;
    }

    return true;
  }

  /**
   * Stores the refresh token in memory, the one current when the write runs, so a slow write never leaves an older token behind. The writes run one at a
   * time with the removal of #end. A write that fails twice (the Keychain refuses `WHEN_UNLOCKED_THIS_DEVICE_ONLY` while the phone is locked; the Keystore
   * fails) leaves the token in memory, never the spent one in its place, and it is written again on the next use of the session.
   */
  #save(): Promise<void> {
    this.#storing = this.#storing.then(async () => {
      const refreshToken = this.#refreshToken;
      if (refreshToken === null) {
        return;
      }

      for (let attempt = 0; attempt < 2; attempt += 1) {
        try {
          await this.store.write(refreshToken);
          this.#unsaved = this.#refreshToken !== refreshToken;
          return;
        } catch {
          // Try once more, then keep it in memory.
        }
      }

      this.#unsaved = true;
    });
    return this.#storing;
  }

  async #end(): Promise<void> {
    this.#generation += 1;
    this.#nextEpoch();
    this.#access = null;
    this.#refreshToken = null;
    this.#unsaved = false;
    this.#set('signedOut');
    // After any write in flight, so the store never keeps a token of the session that ended.
    this.#storing = this.#storing.then(() => this.store.clear().catch(() => undefined));
    await this.#storing;
  }

  #isFresh(expiresAt: number): boolean {
    return expiresAt - EXPIRY_MARGIN_MS > this.now();
  }

  #nextEpoch(): void {
    this.#epoch += 1;
    this.#notify();
  }

  #notify(): void {
    for (const listener of this.#listeners) {
      listener();
    }
  }

  #set(status: SessionStatus): void {
    if (this.#status !== status) {
      this.#status = status;
      this.#notify();
    }
  }
}
