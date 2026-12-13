import { ApiError, spaceKinds, type SpaceKind } from "@hivedesk/api-client";
import { Badge, Button, Card, EmptyState, Field, Notice, Table, formatMoney, formatRange } from "@hivedesk/ui";
import { useState, type FormEvent } from "react";
import { useAuth } from "../auth";
import { useAction, useLoad } from "../hooks";

export function AdminPage() {
  const { api } = useAuth();
  const spaces = useLoad(() => api.spaces.list(true), [api]);
  const bookings = useLoad(() => api.bookings.all({ status: "Confirmed" }), [api]);
  const invoices = useLoad(() => api.invoices.all("Issued"), [api]);
  const action = useAction();
  const spaceName = (id: string) => spaces.data?.find((s) => s.id === id)?.name ?? id;

  async function act(key: string, run: () => Promise<unknown>, ...reload: (() => void)[]) {
    if (await action.run(key, run)) reload.forEach((r) => r());
  }

  return (
    <div className="stack">
      {action.error && <Notice onDismiss={action.clearError}>{action.error}</Notice>}

      <CreateSpaceForm onCreated={spaces.reload} />

      <Card title="Spaces">
        {spaces.data?.length === 0 && <EmptyState>No spaces yet.</EmptyState>}
        {!!spaces.data?.length && (
          <Table head={["Name", "Kind", "Capacity", "Rate", "Status", ""]}>
            {spaces.data.map((s) => (
              <tr key={s.id}>
                <td>{s.name}</td>
                <td>{s.kind}</td>
                <td className="num">{s.capacity}</td>
                <td className="num">{formatMoney(s.hourlyRate)}</td>
                <td>
                  <Badge>{s.isActive ? "Active" : "Inactive"}</Badge>
                </td>
                <td className="actions">
                  {s.isActive && (
                    <>
                      <Button
                        variant="secondary"
                        busy={action.busy === `rate-${s.id}`}
                        onClick={() => {
                          const input = window.prompt(`New hourly rate for ${s.name}`, String(s.hourlyRate));
                          const rate = Number(input);
                          if (input && rate > 0) void act(`rate-${s.id}`, () => api.spaces.changeRate(s.id, rate), spaces.reload);
                        }}
                      >
                        Change rate
                      </Button>
                      <Button
                        variant="danger"
                        busy={action.busy === `off-${s.id}`}
                        onClick={() => {
                          if (window.confirm(`Deactivate ${s.name}? Its upcoming bookings will be cancelled.`))
                            void act(`off-${s.id}`, () => api.spaces.deactivate(s.id), spaces.reload, bookings.reload);
                        }}
                      >
                        Deactivate
                      </Button>
                    </>
                  )}
                </td>
              </tr>
            ))}
          </Table>
        )}
      </Card>

      <Card title="Confirmed bookings" actions={<Button variant="secondary" onClick={bookings.reload}>Refresh</Button>}>
        {bookings.data?.length === 0 && <EmptyState>Nothing to check out.</EmptyState>}
        {!!bookings.data?.length && (
          <Table head={["Space", "Member", "When", "Price", ""]}>
            {bookings.data.map((b) => (
              <tr key={b.id}>
                <td>{spaceName(b.spaceId)}</td>
                <td className="muted">{b.memberId}</td>
                <td>{formatRange(b.startsAt, b.endsAt)}</td>
                <td className="num">{formatMoney(b.price)}</td>
                <td className="actions">
                  <Button
                    variant="secondary"
                    busy={action.busy === `done-${b.id}`}
                    disabled={new Date(b.startsAt) > new Date()}
                    title="Available once the booking has started"
                    onClick={() => act(`done-${b.id}`, () => api.bookings.complete(b.id), bookings.reload, invoices.reload)}
                  >
                    Check out
                  </Button>
                </td>
              </tr>
            ))}
          </Table>
        )}
      </Card>

      <Card title="Unpaid invoices" actions={<Button variant="secondary" onClick={invoices.reload}>Refresh</Button>}>
        {invoices.data?.length === 0 && <EmptyState>All invoices are paid.</EmptyState>}
        {!!invoices.data?.length && (
          <Table head={["Invoice", "Member", "Amount", ""]}>
            {invoices.data.map((i) => (
              <tr key={i.id}>
                <td>{i.number}</td>
                <td className="muted">{i.memberId}</td>
                <td className="num">{formatMoney(i.amount, i.currency)}</td>
                <td className="actions">
                  <Button variant="secondary" busy={action.busy === `pay-${i.id}`} onClick={() => act(`pay-${i.id}`, () => api.invoices.pay(i.id), invoices.reload)}>
                    Mark paid
                  </Button>
                </td>
              </tr>
            ))}
          </Table>
        )}
      </Card>
    </div>
  );
}

function CreateSpaceForm({ onCreated }: { onCreated: () => void }) {
  const { api } = useAuth();
  const [name, setName] = useState("");
  const [kind, setKind] = useState<SpaceKind>("MeetingRoom");
  const [capacity, setCapacity] = useState(6);
  const [rate, setRate] = useState(25);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setFieldErrors({});
    try {
      await api.spaces.create({ name, kind, capacity, hourlyRate: rate });
      setName("");
      onCreated();
    } catch (err) {
      if (err instanceof ApiError && Object.keys(err.fieldErrors).length) setFieldErrors(err.fieldErrors);
      else setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card title="Add a space">
      <form className="form-row" onSubmit={submit}>
        <Field label="Name" error={fieldErrors.name?.[0]}>
          <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Orchard Room" required />
        </Field>
        <Field label="Kind" error={fieldErrors.kind?.[0]}>
          <select value={kind} onChange={(e) => setKind(e.target.value as SpaceKind)}>
            {spaceKinds.map((k) => (
              <option key={k}>{k}</option>
            ))}
          </select>
        </Field>
        <Field label="Capacity">
          <input type="number" min={1} max={30} value={capacity} onChange={(e) => setCapacity(Number(e.target.value))} />
        </Field>
        <Field label="Hourly rate" error={fieldErrors.hourlyRate?.[0]}>
          <input type="number" min={1} step="0.5" value={rate} onChange={(e) => setRate(Number(e.target.value))} />
        </Field>
        <Button type="submit" busy={busy}>
          Add space
        </Button>
      </form>
      {error && <Notice onDismiss={() => setError(null)}>{error}</Notice>}
    </Card>
  );
}
