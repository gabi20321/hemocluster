import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { getSession, login, logout, onSessionExpired, type ApiError, type User } from './api.ts';
import { App } from './App.tsx';

/** Shows the workspace only while someone is logged in. Removing it also ends its polling and open requests. */
export function Session() {
  // undefined while it is not known yet
  const [user, setUser] = useState<User | null>();
  const [message, setMessage] = useState('');
  const loggedIn = useRef(false);

  const enter = useCallback((next: User) => {
    loggedIn.current = true;
    setUser(next);
  }, []);

  const expire = useCallback(() => {
    if (loggedIn.current) setMessage('Your session ended. Log in again to continue.');
    loggedIn.current = false;
    setUser(null);
  }, []);

  useEffect(() => {
    const check = () =>
      getSession().then(enter, (error: ApiError) => {
        if (error.problem?.status === 401) return expire();
        // a short outage must not close a workspace that is already open
        setMessage(error.message);
        setUser((old) => old ?? null);
      });
    check();
    // another tab may have logged in as someone else, and the page must name the person the api records
    window.addEventListener('focus', check);
    const stopListening = onSessionExpired(expire);
    return () => {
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
      {user === undefined ? <p className="quiet">One moment</p> : <LoginForm message={message} onLogin={enter} />}
    </main>
  );
}

function LoginForm({ message, onLogin }: { message: string; onLogin: (user: User) => void }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    setBusy(true);
    setError('');
    try {
      onLogin(await login(String(form.get('username')), String(form.get('password'))));
    } catch (failure) {
      setError((failure as Error).message);
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit}>
      {message && !error && <p role="status">{message}</p>}
      <label>
        Username
        <input name="username" required autoFocus autoComplete="username" maxLength={128} />
      </label>
      <label>
        Password
        <input name="password" type="password" required autoComplete="current-password" maxLength={256} />
      </label>
      {error && <p role="alert" className="form-error">{error}</p>}
      <button type="submit" className="primary" disabled={busy}>{busy ? 'Logging in' : 'Log in'}</button>
    </form>
  );
}
