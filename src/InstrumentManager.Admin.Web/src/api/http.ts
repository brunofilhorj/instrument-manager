/** Falha da API, com o `code` estável do ProblemDetails quando houver. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code?: string,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

export interface HttpClient {
  get<T>(path: string, query?: Record<string, string | undefined>): Promise<T>;
  post<T>(path: string, body?: unknown): Promise<T>;
}

interface HttpClientOptions {
  baseUrl: string;
  accessToken(): string | null;
  onUnauthorized(): void;
}

export function createHttpClient({ baseUrl, accessToken, onUnauthorized }: HttpClientOptions): HttpClient {
  async function send<T>(path: string, init: RequestInit): Promise<T> {
    const token = accessToken();
    const headers = new Headers(init.headers);
    headers.set('Accept', 'application/json');
    if (token) headers.set('Authorization', `Bearer ${token}`);

    const response = await fetch(baseUrl + path, { ...init, headers });
    if (response.ok) return (await response.json()) as T;

    // Uma resposta atrasada do token antigo não derruba a sessão nova.
    if (response.status === 401 && accessToken() === token) onUnauthorized();
    throw await toError(response);
  }

  return {
    get: (path, query = {}) => {
      const search = new URLSearchParams();
      for (const [name, value] of Object.entries(query)) if (value) search.set(name, value);
      return send(search.size > 0 ? `${path}?${search}` : path, { method: 'GET' });
    },
    post: (path, body) =>
      send(path, {
        method: 'POST',
        ...(body === undefined
          ? {}
          : { body: JSON.stringify(body), headers: { 'Content-Type': 'application/json' } }),
      }),
  };
}

const StatusMessages: Record<number, string> = {
  401: 'Sua sessão expirou. Entre de novo.',
  403: 'Você não tem permissão para esta ação.',
  404: 'Registro não encontrado.',
};

async function toError(response: Response): Promise<ApiError> {
  const problem = (await response.json().catch(() => null)) as {
    detail?: string;
    code?: string;
    errors?: Record<string, string[]>;
  } | null;
  const message =
    problem?.detail ??
    Object.values(problem?.errors ?? {}).flat()[0] ??
    StatusMessages[response.status] ??
    `A API respondeu ${response.status}.`;
  return new ApiError(response.status, message, problem?.code);
}
