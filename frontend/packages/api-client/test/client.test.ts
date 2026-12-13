import { describe, expect, it, vi } from "vitest";
import { ApiError, createApiClient, query } from "../src/index";

function fakeFetch(status: number, body?: unknown) {
  return vi.fn<typeof fetch>(async () =>
    new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: { "Content-Type": "application/json" },
    }),
  );
}

describe("query", () => {
  it("drops empty values and encodes the rest", () => {
    expect(query({ spaceId: "a b", status: undefined, date: "", page: 2 })).toBe("?spaceId=a+b&page=2");
    expect(query({})).toBe("");
  });
});

describe("createApiClient", () => {
  it("sends the bearer token and JSON body", async () => {
    const fetch = fakeFetch(201, { id: "b1" });
    const api = createApiClient({ getAccessToken: () => "token-123", fetch });

    await api.bookings.create({ spaceId: "s1", startsAt: "2030-01-01T10:00:00Z", endsAt: "2030-01-01T11:00:00Z" });

    const [url, init] = fetch.mock.calls[0]!;
    expect(url).toBe("/api/bookings");
    expect(init?.method).toBe("POST");
    expect((init?.headers as Record<string, string>).Authorization).toBe("Bearer token-123");
    expect(JSON.parse(init?.body as string)).toMatchObject({ spaceId: "s1" });
  });

  it("omits the authorization header when signed out", async () => {
    const fetch = fakeFetch(200, []);
    const api = createApiClient({ getAccessToken: async () => undefined, fetch });

    await api.spaces.list();

    expect((fetch.mock.calls[0]![1]?.headers as Record<string, string>).Authorization).toBeUndefined();
  });

  it("turns problem details into an ApiError with the API's code", async () => {
    const fetch = fakeFetch(409, { title: "The space is already booked for part of that time.", code: "slot_taken" });
    const api = createApiClient({ getAccessToken: () => "t", fetch });

    const error = await api.bookings.create({ spaceId: "s", startsAt: "", endsAt: "" }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 409, code: "slot_taken", message: "The space is already booked for part of that time." });
  });

  it("prefers field errors for validation failures", async () => {
    const fetch = fakeFetch(400, { title: "One or more validation errors occurred.", errors: { name: ["'Name' must not be empty."] } });
    const api = createApiClient({ getAccessToken: () => "t", fetch });

    const error = (await api.spaces.create({ name: "", kind: "HotDesk", capacity: 1, hourlyRate: 1 }).catch((e: unknown) => e)) as ApiError;

    expect(error.message).toBe("'Name' must not be empty.");
    expect(error.fieldErrors.name).toHaveLength(1);
  });

  it("returns undefined for 204 responses", async () => {
    const api = createApiClient({ getAccessToken: () => "t", fetch: vi.fn<typeof fetch>(async () => new Response(null, { status: 204 })) });

    await expect(api.spaces.deactivate("s1")).resolves.toBeUndefined();
  });
});
