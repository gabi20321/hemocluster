import { useRef, useState } from 'react';
import { setUserRole, useGet, type ManagedUser, type User } from './api.ts';

type Role = User['role'];

export const ROLE_LABELS: Record<Role, string> = { VIEWER: 'Viewer', REVIEWER: 'Reviewer', ADMIN: 'Admin' };

/** Lets an admin give the people who created an account more access. */
export function Users({ username }: { username: string }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [open, setOpen] = useState(false);
  const [changed, setChanged] = useState<Record<string, Role>>({});
  const [message, setMessage] = useState('');
  const [failure, setFailure] = useState('');
  const { data: users, error } = useGet<ManagedUser[]>(open ? '/users' : null);

  async function change(user: ManagedUser, role: Role) {
    const before = changed[user.id] ?? user.role;
    setChanged((old) => ({ ...old, [user.id]: role }));
    setMessage('');
    setFailure('');
    try {
      await setUserRole(user.id, role);
      setMessage(`${user.username} now has the role ${ROLE_LABELS[role]}.`);
    } catch (problem) {
      setChanged((old) => ({ ...old, [user.id]: before }));
      setFailure(`The role of ${user.username} was not changed. ${(problem as Error).message}`);
    }
  }

  return (
    <>
      <button
        type="button"
        onClick={() => {
          setChanged({});
          setMessage('');
          setFailure('');
          setOpen(true);
          dialog.current?.showModal();
        }}
      >
        Users
      </button>
      <dialog ref={dialog} aria-labelledby="users-title" onClose={() => setOpen(false)}>
        <h2 id="users-title">Users</h2>
        <p className="quiet">New accounts start as Viewer. Reviewers can also upload, correct and export. Admins can also sign off slides and change roles.</p>
        {error && <p role="alert" className="form-error">{error}</p>}
        {!users && !error && <p className="quiet">Loading users</p>}
        {users && (
          <div className="users">
            <table>
              <thead>
                <tr>
                  <th scope="col">Username</th>
                  <th scope="col">Role</th>
                </tr>
              </thead>
              <tbody>
                {users.map((user) => (
                  <tr key={user.id}>
                    <th scope="row">
                      {user.username}
                      {user.disabled && <span className="quiet"> (disabled)</span>}
                    </th>
                    <td>
                      {user.username === username ? (
                        `${ROLE_LABELS[user.role]} (you)`
                      ) : (
                        <select
                          aria-label={`Role of ${user.username}`}
                          value={changed[user.id] ?? user.role}
                          onChange={(event) => change(user, event.target.value as Role)}
                        >
                          {Object.entries(ROLE_LABELS).map(([role, label]) => (
                            <option key={role} value={role}>{label}</option>
                          ))}
                        </select>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <div role="status">{message && <p className="notice">{message}</p>}</div>
        {failure && <p role="alert" className="form-error">{failure}</p>}
        <button type="button" onClick={() => dialog.current?.close()}>Close</button>
      </dialog>
    </>
  );
}
