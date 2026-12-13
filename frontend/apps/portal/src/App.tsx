import { Button, Notice } from "@hivedesk/ui";
import { useState } from "react";
import { useAuth } from "./auth";
import { AdminPage } from "./pages/AdminPage";
import { MyBookingsPage, MyInvoicesPage } from "./pages/MemberPages";
import { SpacesPage } from "./pages/SpacesPage";

type Tab = "spaces" | "bookings" | "invoices" | "admin";

export function App() {
  const auth = useAuth();
  const [tab, setTab] = useState<Tab>("spaces");
  const [bookingsVersion, setBookingsVersion] = useState(0);

  if (auth.loading) return <main className="centered muted">Loading…</main>;

  if (!auth.user) {
    return (
      <main className="centered">
        <div className="welcome">
          <Logo />
          <h1>HiveDesk</h1>
          <p className="muted">Book desks, offices and meeting rooms in your coworking space.</p>
          {auth.error && <Notice>{auth.error}</Notice>}
          <Button onClick={() => void auth.signIn()}>Sign in</Button>
        </div>
      </main>
    );
  }

  const tabs: [Tab, string][] = [
    ["spaces", "Book a space"],
    ["bookings", "My bookings"],
    ["invoices", "My invoices"],
    ...(auth.isAdmin ? ([["admin", "Admin"]] as [Tab, string][]) : []),
  ];

  return (
    <div className="shell">
      <header className="topbar">
        <div className="brand">
          <Logo />
          <span>HiveDesk</span>
        </div>
        <nav className="tabs" aria-label="Sections">
          {tabs.map(([id, label]) => (
            <button key={id} className={`tab ${tab === id ? "is-active" : ""}`} aria-current={tab === id ? "page" : undefined} onClick={() => setTab(id)}>
              {label}
            </button>
          ))}
        </nav>
        <div className="user">
          <span className="muted">{auth.displayName}</span>
          <Button variant="secondary" onClick={() => void auth.signOut()}>
            Sign out
          </Button>
        </div>
      </header>
      <main className="content">
        {tab === "spaces" && <SpacesPage onBooked={() => setBookingsVersion((v) => v + 1)} />}
        {tab === "bookings" && <MyBookingsPage refreshKey={bookingsVersion} />}
        {tab === "invoices" && <MyInvoicesPage />}
        {tab === "admin" && auth.isAdmin && <AdminPage />}
      </main>
    </div>
  );
}

function Logo() {
  return (
    <svg className="logo" viewBox="0 0 100 100" aria-hidden="true">
      <polygon points="50,5 90,27 90,73 50,95 10,73 10,27" />
    </svg>
  );
}
