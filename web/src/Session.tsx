import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { getSession, login, logout, onSessionExpired, register, type ApiError, type User } from './api.ts';
import { App } from './App.tsx';

/** Shows the workspace only while someone is logged in. Removing it also ends its polling and open requests. */
export function Session() {
  // undefined while it is not known yet
  const [user, setUser] = useState<User | null>();
  const [message, setMessage] = useState('');
  const [outage, setOutage] = useState('');
  const loggedIn = useRef(false);

  const enter = useCallback((next: User) => {
    loggedIn.current = true;
    setUser(next);
  }, []);

  const expire = useCallback(() => {
    if (loggedIn.current) setMessage('Your session ended. Sign in again to continue.');
    loggedIn.current = false;
    setUser(null);
  }, []);

  useEffect(() => {
    let stopped = false;
    let retry = 0;
    const check = async () => {
      clearTimeout(retry);
      try {
        const next = await getSession();
        if (stopped) return;
        setOutage('');
        enter(next);
      } catch (failure) {
        if (stopped) return;
        const error = failure as ApiError;
        if (error.problem?.status === 401) {
          setOutage('');
          return expire();
        }
        // a short outage must not close a workspace that is already open
        setOutage(error.message);
        setUser((old) => old ?? null);
        // the api may only be restarting, so the message goes away by itself
        retry = setTimeout(check, 3000);
      }
    };
    void check();
    // another tab may have logged in as someone else, and the page must name the person the api records
    window.addEventListener('focus', check);
    const stopListening = onSessionExpired(expire);
    return () => {
      stopped = true;
      clearTimeout(retry);
      window.removeEventListener('focus', check);
      stopListening();
    };
  }, [enter, expire]);

  async function leave() {
    loggedIn.current = false;
    setMessage('');
    setUser(undefined);
    await logout().catch((error: ApiError) => {
      if (error.problem?.status !== 401) setMessage(`You may still be logged in. ${error.message}`);
    });
    setUser(null);
  }

  if (user) return <App key={user.username} user={user} onLogout={leave} />;
  return (
    <main className="login">
      <h1>HemoCluster</h1>
      {user === undefined ? <p className="quiet">One moment</p> : <AccountForm message={outage || message} onEnter={enter} />}
    </main>
  );
}

function AccountForm({ message, onEnter }: { message: string; onEnter: (user: User) => void }) {
  const [creating, setCreating] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const username = String(form.get('username'));
    const password = String(form.get('password'));
    // nobody can reset a mistyped password by email
    if (creating && password !== form.get('repeat')) return setError('The two passwords are different.');
    setBusy(true);
    setError('');
    try {
      onEnter(await (creating ? register : login)(username, password));
    } catch (failure) {
      setError((failure as Error).message);
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit}>
      <h2>{creating ? 'Create account' : 'Sign in'}</h2>
      {message && !error && <p role="status">{message}</p>}
      <label>
        Username
        {/* same rule as in AuthEndpoints, spaces around the name are removed there */}
        <input
          name="username"
          required
          autoFocus
          autoComplete="username"
          autoCapitalize="none"
          spellCheck={false}
          maxLength={128}
          pattern={creating ? '\\s*[A-Za-z0-9._@\\-]{3,64}\\s*' : undefined}
          title={creating ? '3 to 64 letters, digits or . _ - @' : undefined}
          aria-describedby={creating ? 'username-hint' : undefined}
        />
      </label>
      {creating && <p id="username-hint" className="quiet">3 to 64 letters, digits or . _ - @</p>}
      <label>
        Password
        <input
          name="password"
          type="password"
          required
          autoComplete={creating ? 'new-password' : 'current-password'}
          minLength={creating ? 12 : undefined}
          maxLength={256}
          aria-describedby={creating ? 'password-hint' : undefined}
        />
      </label>
      {creating && (
        <>
          <p id="password-hint" className="quiet">At least 12 characters</p>
          <label>
            Repeat password
            <input name="repeat" type="password" required autoComplete="new-password" maxLength={256} />
          </label>
        </>
      )}
      {error && <p role="alert" className="form-error">{error}</p>}
      <button type="submit" className="primary" disabled={busy}>
        {creating ? (busy ? 'Creating account' : 'Create account') : busy ? 'Signing in' : 'Sign in'}
      </button>
      <p className="switch">
        {creating ? 'Already have an account?' : 'No account yet?'}
        <button
          type="button"
          className="link"
          disabled={busy}
          onClick={() => {
            setCreating(!creating);
            setError('');
          }}
        >
          {creating ? 'Sign in' : 'Create account'}
        </button>
      </p>
    </form>
  );
}
