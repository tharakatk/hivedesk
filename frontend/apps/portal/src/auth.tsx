import { createApiClient, type ApiClient } from "@hivedesk/api-client";
import { UserManager, WebStorageStateStore, type User } from "oidc-client-ts";
import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from "react";

// Authorization Code + PKCE against Keycloak. The portal is a public client:
// it holds no secret, and tokens live in session storage for this tab only.
const userManager = new UserManager({
  authority: import.meta.env.VITE_OIDC_AUTHORITY ?? "http://localhost:8080/realms/hivedesk",
  client_id: import.meta.env.VITE_OIDC_CLIENT_ID ?? "hivedesk-portal",
  redirect_uri: `${window.location.origin}/`,
  post_logout_redirect_uri: `${window.location.origin}/`,
  response_type: "code",
  scope: "openid profile email",
  userStore: new WebStorageStateStore({ store: window.sessionStorage }),
  automaticSilentRenew: true,
});

/** Keycloak puts realm roles in the access token: { realm_access: { roles: [...] } }. */
export function rolesFromAccessToken(token: string | undefined): string[] {
  const payload = token?.split(".")[1];
  if (!payload) return [];
  try {
    const json = atob(payload.replace(/-/g, "+").replace(/_/g, "/"));
    const claims = JSON.parse(json) as { realm_access?: { roles?: string[] } };
    return claims.realm_access?.roles ?? [];
  } catch {
    return [];
  }
}

interface AuthState {
  loading: boolean;
  user: User | null;
  displayName: string;
  isAdmin: boolean;
  error: string | null;
  signIn: () => Promise<void>;
  signOut: () => Promise<void>;
  api: ApiClient;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    async function init() {
      try {
        const params = new URLSearchParams(window.location.search);
        if (params.has("code") && params.has("state")) {
          const signedIn = await userManager.signinRedirectCallback();
          window.history.replaceState({}, document.title, window.location.pathname);
          if (!cancelled) setUser(signedIn);
        } else {
          const existing = await userManager.getUser();
          if (!cancelled) setUser(existing && !existing.expired ? existing : null);
        }
      } catch (e) {
        if (!cancelled) setError(e instanceof Error ? e.message : String(e));
      } finally {
        if (!cancelled) setLoading(false);
      }
    }
    void init();

    const onLoaded = (u: User) => setUser(u);
    const onSignedOut = () => setUser(null);
    userManager.events.addUserLoaded(onLoaded);
    userManager.events.addUserSignedOut(onSignedOut);
    userManager.events.addAccessTokenExpired(onSignedOut);
    return () => {
      cancelled = true;
      userManager.events.removeUserLoaded(onLoaded);
      userManager.events.removeUserSignedOut(onSignedOut);
      userManager.events.removeAccessTokenExpired(onSignedOut);
    };
  }, []);

  const value = useMemo<AuthState>(() => {
    const roles = rolesFromAccessToken(user?.access_token);
    return {
      loading,
      user,
      error,
      displayName: user?.profile.name ?? user?.profile.preferred_username ?? "",
      isAdmin: roles.includes("admin"),
      signIn: () => userManager.signinRedirect(),
      signOut: () => userManager.signoutRedirect(),
      api: createApiClient({ getAccessToken: async () => (await userManager.getUser())?.access_token }),
    };
  }, [loading, user, error]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const auth = useContext(AuthContext);
  if (!auth) throw new Error("useAuth must be used inside <AuthProvider>.");
  return auth;
}
