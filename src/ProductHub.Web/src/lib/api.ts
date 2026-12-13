export const API =
  import.meta.env.VITE_API_URL ??
  `${window.location.protocol}//${window.location.hostname}:5099`;

export class ApiError extends Error {
  constructor(
    message: string,
    public status: number,
    public fields: Record<string, string[]> = {},
    public code?: string,
  ) {
    super(message);
  }
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  if (init?.body && !(init.body instanceof FormData))
    headers.set("Content-Type", "application/json");
  const response = await fetch(`${API}${path}`, {
    ...init,
    credentials: "include",
    headers,
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => null);
    const fields = problem?.errors ?? {};
    const message =
      problem?.detail ??
      problem?.title ??
      `${response.status} ${response.statusText}`;
    throw new ApiError(message, response.status, fields, problem?.errorCode);
  }
  return response.status === 204 ? (undefined as T) : response.json();
}
