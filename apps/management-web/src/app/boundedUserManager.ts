import { ErrorTimeout, UserManager, type SigninSilentArgs, type User } from 'oidc-client-ts';

/**
 * Bounds a whole silent renewal. The library's automatic renewal passes no timeout, which drops the configured one
 * from the token request, and what it does bound is each request up to its response headers.
 */
export class BoundedUserManager extends UserManager {
  override signinSilent(args: SigninSilentArgs = {}): Promise<User | null> {
    const seconds = args.silentRequestTimeoutInSeconds ?? this.settings.silentRequestTimeoutInSeconds;
    const renewal = super.signinSilent({ ...args, silentRequestTimeoutInSeconds: seconds });
    let timer: ReturnType<typeof setTimeout> | undefined;
    const bound = new Promise<never>((_resolve, reject) => {
      timer = setTimeout(() => reject(new ErrorTimeout('The renewal was not answered in time')), seconds * 1000);
    });
    return Promise.race([renewal, bound]).finally(() => clearTimeout(timer));
  }
}
