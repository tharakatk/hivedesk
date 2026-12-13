import { Badge, Button, Card, EmptyState, Notice, Table, formatMoney, formatRange } from "@hivedesk/ui";
import { useAuth } from "../auth";
import { useAction, useLoad } from "../hooks";

export function useSpaceNames() {
  const { api } = useAuth();
  const spaces = useLoad(() => api.spaces.list(), [api]);
  return (id: string) => spaces.data?.find((s) => s.id === id)?.name ?? "Unavailable space";
}

export function MyBookingsPage({ refreshKey }: { refreshKey: number }) {
  const { api } = useAuth();
  const bookings = useLoad(() => api.bookings.mine(), [api, refreshKey]);
  const spaceName = useSpaceNames();
  const action = useAction();

  async function cancel(id: string) {
    if (await action.run(id, () => api.bookings.cancel(id))) bookings.reload();
  }

  return (
    <Card title="My bookings">
      {(bookings.error || action.error) && <Notice onDismiss={action.clearError}>{bookings.error ?? action.error}</Notice>}
      {bookings.data?.length === 0 && <EmptyState>You have no bookings yet.</EmptyState>}
      {!!bookings.data?.length && (
        <Table head={["Space", "When", "Price", "Status", ""]}>
          {bookings.data.map((b) => {
            const cancellable = b.status === "Confirmed" && new Date(b.startsAt) > new Date();
            return (
              <tr key={b.id}>
                <td>{spaceName(b.spaceId)}</td>
                <td>{formatRange(b.startsAt, b.endsAt)}</td>
                <td className="num">{formatMoney(b.price)}</td>
                <td title={b.cancellationReason ?? undefined}>
                  <Badge>{b.status}</Badge>
                </td>
                <td className="actions">
                  {cancellable && (
                    <Button variant="secondary" busy={action.busy === b.id} onClick={() => cancel(b.id)}>
                      Cancel
                    </Button>
                  )}
                </td>
              </tr>
            );
          })}
        </Table>
      )}
    </Card>
  );
}

export function MyInvoicesPage() {
  const { api } = useAuth();
  const invoices = useLoad(() => api.invoices.mine(), [api]);
  const outstanding = invoices.data?.filter((i) => i.status === "Issued").reduce((sum, i) => sum + i.amount, 0) ?? 0;

  return (
    <Card title="My invoices" actions={<span className="muted">Outstanding: {formatMoney(outstanding)}</span>}>
      {invoices.error && <Notice>{invoices.error}</Notice>}
      {invoices.data?.length === 0 && <EmptyState>Invoices appear here after you check out of a booking.</EmptyState>}
      {!!invoices.data?.length && (
        <Table head={["Invoice", "Issued", "Hours", "Rate", "Amount", "Status"]}>
          {invoices.data.map((i) => (
            <tr key={i.id}>
              <td>{i.number}</td>
              <td>{new Date(i.issuedAt).toLocaleDateString()}</td>
              <td className="num">{i.hours}</td>
              <td className="num">{formatMoney(i.hourlyRate, i.currency)}</td>
              <td className="num">{formatMoney(i.amount, i.currency)}</td>
              <td>
                <Badge>{i.status}</Badge>
              </td>
            </tr>
          ))}
        </Table>
      )}
    </Card>
  );
}
