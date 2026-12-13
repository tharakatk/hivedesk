// Typed client for the HiveDesk API. The portal never calls fetch directly:
// every endpoint, payload and error shape lives here.

export type SpaceKind = "HotDesk" | "PrivateOffice" | "MeetingRoom";
export const spaceKinds: readonly SpaceKind[] = ["HotDesk", "PrivateOffice", "MeetingRoom"];

export interface Space {
  id: string;
  name: string;
  kind: SpaceKind;
  capacity: number;
  hourlyRate: number;
  isActive: boolean;
}

export type BookingStatus = "Confirmed" | "Cancelled" | "Completed";

export interface Booking {
  id: string;
  spaceId: string;
  memberId: string;
  startsAt: string;
  endsAt: string;
  hourlyRate: number;
  price: number;
  status: BookingStatus;
  cancellationReason: string | null;
}

export type InvoiceStatus = "Issued" | "Paid";

export interface Invoice {
  id: string;
  number: string;
  bookingId: string;
  memberId: string;
  spaceId: string;
  hours: number;
  hourlyRate: number;
  amount: number;
  currency: string;
  status: InvoiceStatus;
  issuedAt: string;
  paidAt: string | null;
}

export interface TimeSlot {
  startsAt: string;
  endsAt: string;
}

export interface NewSpace {
  name: string;
  kind: SpaceKind;
  capacity: number;
  hourlyRate: number;
}

export interface NewBooking {
  spaceId: string;
  startsAt: string;
  endsAt: string;
}

/** RFC 9457 problem details, as the API returns them for every failure. */
export interface ProblemDetails {
  status: number;
  title?: string;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;
  readonly fieldErrors: Record<string, string[]>;

  constructor(problem: ProblemDetails) {
    super(ApiError.describe(problem));
    this.name = "ApiError";
    this.status = problem.status;
    this.code = problem.code;
    this.fieldErrors = problem.errors ?? {};
  }

  /** One readable sentence for a toast or an inline message. */
  static describe(problem: ProblemDetails): string {
    const fields = Object.values(problem.errors ?? {}).flat();
    if (fields.length > 0) return fields.join(" ");
    if (problem.title) return problem.title;
    if (problem.status === 401) return "Your session has expired. Sign in again.";
    if (problem.status === 403) return "You don't have permission to do that.";
    return `The request failed (${problem.status}).`;
  }
}

export interface ApiClientOptions {
  /** Base URL of the API, e.g. "" when the dev server proxies /api. */
  baseUrl?: string;
  /** Returns the current access token, or undefined when signed out. */
  getAccessToken: () => Promise<string | undefined> | string | undefined;
  fetch?: typeof fetch;
}

export function query(params: Record<string, string | number | boolean | undefined | null>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== "") search.set(key, String(value));
  }
  const text = search.toString();
  return text ? `?${text}` : "";
}

export function createApiClient(options: ApiClientOptions) {
  const baseUrl = options.baseUrl ?? "";
  const doFetch = options.fetch ?? fetch.bind(globalThis);

  async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
    const headers: Record<string, string> = { Accept: "application/json" };
    const token = await options.getAccessToken();
    if (token) headers.Authorization = `Bearer ${token}`;
    if (body !== undefined) headers["Content-Type"] = "application/json";

    const response = await doFetch(`${baseUrl}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });

    if (!response.ok) {
      let problem: ProblemDetails = { status: response.status };
      try {
        problem = { ...(await response.json()), status: response.status };
      } catch {
        // Not JSON (e.g. a proxy error page): keep the bare status.
      }
      throw new ApiError(problem);
    }
    if (response.status === 204) return undefined as T;
    return (await response.json()) as T;
  }

  return {
    spaces: {
      list: (includeInactive = false) => request<Space[]>("GET", `/api/spaces${query({ includeInactive: includeInactive || undefined })}`),
      get: (id: string) => request<Space>("GET", `/api/spaces/${id}`),
      create: (space: NewSpace) => request<Space>("POST", "/api/spaces", space),
      changeRate: (id: string, hourlyRate: number) => request<Space>("PUT", `/api/spaces/${id}/rate`, { hourlyRate }),
      deactivate: (id: string) => request<void>("POST", `/api/spaces/${id}/deactivate`),
    },
    bookings: {
      mine: () => request<Booking[]>("GET", "/api/bookings/mine"),
      all: (filter: { spaceId?: string; status?: BookingStatus } = {}) => request<Booking[]>("GET", `/api/bookings${query(filter)}`),
      availability: (spaceId: string, date: string) => request<TimeSlot[]>("GET", `/api/bookings/availability${query({ spaceId, date })}`),
      create: (booking: NewBooking) => request<Booking>("POST", "/api/bookings", booking),
      cancel: (id: string, reason?: string) => request<Booking>("POST", `/api/bookings/${id}/cancel`, { reason }),
      complete: (id: string) => request<Booking>("POST", `/api/bookings/${id}/complete`),
    },
    invoices: {
      mine: () => request<Invoice[]>("GET", "/api/invoices/mine"),
      all: (status?: InvoiceStatus) => request<Invoice[]>("GET", `/api/invoices${query({ status })}`),
      pay: (id: string) => request<Invoice>("POST", `/api/invoices/${id}/pay`),
    },
  };
}

export type ApiClient = ReturnType<typeof createApiClient>;
