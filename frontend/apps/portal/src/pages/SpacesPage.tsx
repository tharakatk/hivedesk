import type { Space } from "@hivedesk/api-client";
import { Button, Card, EmptyState, Field, Notice, formatMoney, formatRange } from "@hivedesk/ui";
import { useState } from "react";
import { useAuth } from "../auth";
import { useAction, useLoad } from "../hooks";

const kindLabels: Record<Space["kind"], string> = {
  HotDesk: "Hot desk",
  PrivateOffice: "Private office",
  MeetingRoom: "Meeting room",
};

const durations = Array.from({ length: 16 }, (_, i) => (i + 1) * 30); // 30 minutes .. 8 hours

function today(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

export function SpacesPage({ onBooked }: { onBooked: () => void }) {
  const { api } = useAuth();
  const spaces = useLoad(() => api.spaces.list(), [api]);
  const [selected, setSelected] = useState<Space | null>(null);

  return (
    <div className="stack">
      {spaces.error && <Notice>{spaces.error}</Notice>}
      <div className="grid">
        {spaces.data?.map((space) => (
          <button key={space.id} className={`space-tile ${selected?.id === space.id ? "is-selected" : ""}`} onClick={() => setSelected(space)}>
            <span className="space-tile__kind">{kindLabels[space.kind]}</span>
            <strong>{space.name}</strong>
            <span className="space-tile__meta">
              {space.capacity} {space.capacity === 1 ? "person" : "people"} · {formatMoney(space.hourlyRate)}/h
            </span>
          </button>
        ))}
      </div>
      {spaces.data?.length === 0 && <EmptyState>No spaces yet. An admin can add some on the Admin tab.</EmptyState>}
      {selected && <BookingForm key={selected.id} space={selected} onBooked={onBooked} />}
    </div>
  );
}

function BookingForm({ space, onBooked }: { space: Space; onBooked: () => void }) {
  const { api } = useAuth();
  const [date, setDate] = useState(today());
  const [time, setTime] = useState("10:00");
  const [minutes, setMinutes] = useState(60);
  const [booked, setBooked] = useState<string | null>(null);
  const busy = useLoad(() => api.bookings.availability(space.id, date), [api, space.id, date]);
  const action = useAction();

  const start = new Date(`${date}T${time}`);
  const end = new Date(start.getTime() + minutes * 60_000);

  async function book() {
    setBooked(null);
    const ok = await action.run("book", () => api.bookings.create({ spaceId: space.id, startsAt: start.toISOString(), endsAt: end.toISOString() }));
    if (ok) {
      setBooked(`Booked ${space.name} for ${formatRange(start.toISOString(), end.toISOString())}.`);
      busy.reload();
      onBooked();
    }
  }

  return (
    <Card title={`Book ${space.name}`}>
      <div className="form-row">
        <Field label="Date">
          <input type="date" value={date} min={today()} onChange={(e) => setDate(e.target.value)} />
        </Field>
        <Field label="Start">
          <input type="time" value={time} step={900} onChange={(e) => setTime(e.target.value)} />
        </Field>
        <Field label="Duration">
          <select value={minutes} onChange={(e) => setMinutes(Number(e.target.value))}>
            {durations.map((m) => (
              <option key={m} value={m}>
                {m < 60 ? `${m} min` : `${m / 60} h`}
              </option>
            ))}
          </select>
        </Field>
        <div className="form-row__summary">
          <span className="muted">Estimated</span>
          <strong>{formatMoney((space.hourlyRate * minutes) / 60)}</strong>
        </div>
        <Button onClick={book} busy={action.busy === "book"}>
          Book
        </Button>
      </div>

      <div className="stack-sm">
        {action.error && <Notice onDismiss={action.clearError}>{action.error}</Notice>}
        {booked && <Notice tone="success">{booked}</Notice>}
        <h3 className="subhead">Already booked that day (UTC date)</h3>
        {busy.data?.length ? (
          <ul className="slots">
            {busy.data.map((slot) => (
              <li key={slot.startsAt}>{formatRange(slot.startsAt, slot.endsAt)}</li>
            ))}
          </ul>
        ) : (
          <EmptyState>{busy.loading ? "Checking…" : "Free all day."}</EmptyState>
        )}
      </div>
    </Card>
  );
}
