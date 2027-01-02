import { useAuth } from 'react-oidc-context';
import { grantedScopes } from '../navigation/grantedScopes';

/**
 * Whether the session was granted this scope, read the way the shell gates a nav entry. The server
 * stays the authority: this only keeps the console from offering what would be refused.
 */
export function useGrantedScope(scope: string): boolean {
  // `useAuth()` is undefined outside an AuthProvider; without a session nothing is granted.
  const auth = useAuth();
  return grantedScopes(auth?.user ?? undefined).has(scope);
}
