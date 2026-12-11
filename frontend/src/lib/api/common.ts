/**
 * Normalized API origin (no trailing slash).
 * In the browser always uses the current site + `/api` so auth redirects never
 * stick to a stale localhost baked in at build time.
 */
export function getApiBaseUrl(): string {
  if (typeof window !== 'undefined') {
    return `${window.location.origin}/api`;
  }

  const configured = process.env.NEXT_PUBLIC_API_URL?.trim();
  if (!configured) {
    return '/api';
  }

  if (configured.startsWith('http://') || configured.startsWith('https://')) {
    return configured.replace(/\/$/, '');
  }

  return `https://${configured.replace(/\/$/, '')}`;
}

/** For middleware: login URL on the same host the user opened. */
export function getAuthLoginUrl(requestUrl: string): URL {
  return new URL('/api/auth/login', requestUrl);
}

/** Default for cookie-authenticated API calls. */
export const apiCredentials: RequestCredentials = 'include';

/**
 * Best-effort message from a failed JSON API response (`error` or `message`),
 * otherwise response text, otherwise `fallback`.
 */
export function readErrorMessage(
  res: Response,
  fallback: string
): Promise<string> {
  return res
    .clone()
    .json()
    .then((data) => {
      const error =
        typeof data?.error === 'string'
          ? data.error
          : typeof data?.Error === 'string'
            ? data.Error
            : typeof data?.message === 'string'
              ? data.message
              : typeof data?.title === 'string'
                ? data.title
                : null;
      const details =
        typeof data?.details === 'string'
          ? data.details
          : typeof data?.Details === 'string'
            ? data.Details
            : typeof data?.detail === 'string'
              ? data.detail
              : null;
      const validation =
        data?.errors && typeof data.errors === 'object'
          ? Object.values(data.errors as Record<string, unknown>)
              .flatMap((v) => (Array.isArray(v) ? v : [v]))
              .filter(
                (v): v is string => typeof v === 'string' && v.trim() !== ''
              )
              .join('; ')
          : null;
      if (error && details) return `${error}: ${details}`;
      if (error && validation) return `${error}: ${validation}`;
      return error || details || validation || fallback;
    })
    .catch(async () => {
      const text = (await res.text().catch(() => '')).trim();
      if (text) return text.slice(0, 300);
      if (res.status === 404) return `${fallback} (404)`;
      if (res.status === 401 || res.status === 403) {
        return `${fallback} (${res.status})`;
      }
      return fallback;
    });
}
