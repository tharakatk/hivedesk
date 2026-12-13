// Small shared component kit. Styling lives in styles.css, driven by CSS
// variables, so apps can theme it without touching components.
import type { ButtonHTMLAttributes, ReactNode } from "react";

export function Button({
  variant = "primary",
  busy = false,
  children,
  disabled,
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: "primary" | "secondary" | "danger"; busy?: boolean }) {
  return (
    <button className={`hd-button hd-button--${variant}`} disabled={disabled || busy} aria-busy={busy} {...rest}>
      {busy ? "Working…" : children}
    </button>
  );
}

export function Card({ title, actions, children }: { title?: ReactNode; actions?: ReactNode; children: ReactNode }) {
  return (
    <section className="hd-card">
      {(title || actions) && (
        <header className="hd-card__header">
          {title && <h2>{title}</h2>}
          {actions && <div className="hd-card__actions">{actions}</div>}
        </header>
      )}
      {children}
    </section>
  );
}

const badgeTones: Record<string, string> = {
  Confirmed: "info",
  Issued: "info",
  Completed: "success",
  Paid: "success",
  Cancelled: "muted",
  Inactive: "muted",
};

export function Badge({ children }: { children: string }) {
  return <span className={`hd-badge hd-badge--${badgeTones[children] ?? "info"}`}>{children}</span>;
}

export function Field({ label, error, children }: { label: string; error?: string; children: ReactNode }) {
  return (
    <label className="hd-field">
      <span className="hd-field__label">{label}</span>
      {children}
      {error && <span className="hd-field__error">{error}</span>}
    </label>
  );
}

export function Notice({ tone = "error", children, onDismiss }: { tone?: "error" | "success"; children: ReactNode; onDismiss?: () => void }) {
  return (
    <div className={`hd-notice hd-notice--${tone}`} role={tone === "error" ? "alert" : "status"}>
      <span>{children}</span>
      {onDismiss && (
        <button className="hd-notice__close" onClick={onDismiss} aria-label="Dismiss">
          ×
        </button>
      )}
    </div>
  );
}

export function EmptyState({ children }: { children: ReactNode }) {
  return <p className="hd-empty">{children}</p>;
}

export function Table({ head, children }: { head: string[]; children: ReactNode }) {
  return (
    <div className="hd-table-wrap">
      <table className="hd-table">
        <thead>
          <tr>
            {head.map((h) => (
              <th key={h}>{h}</th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

export function formatMoney(amount: number, currency = "USD"): string {
  return new Intl.NumberFormat(undefined, { style: "currency", currency }).format(amount);
}

export function formatRange(startsAt: string, endsAt: string): string {
  const start = new Date(startsAt);
  const end = new Date(endsAt);
  const day = start.toLocaleDateString(undefined, { weekday: "short", day: "numeric", month: "short" });
  const time = (d: Date) => d.toLocaleTimeString(undefined, { hour: "2-digit", minute: "2-digit" });
  return `${day}, ${time(start)}–${time(end)}`;
}
