import { NavLink, Outlet } from "react-router-dom";
import { getLocalKey } from "../lib/api";

const links = [
  { to: "/", label: "Accueil", end: true },
  { to: "/equipements", label: "Équipements" },
  { to: "/maison", label: "Maison" },
  { to: "/scenarios", label: "Scénarios" },
  { to: "/energie", label: "Énergie" },
  { to: "/plus", label: "Plus" },
];

export function Shell() {
  const signedIn = !!getLocalKey();
  return (
    <div className="min-h-screen">
      <header className="sticky top-0 z-20 border-b border-[var(--line)] bg-[#21141ef2] backdrop-blur-md">
        <div className="mx-auto max-w-[1440px] px-4 md:px-[clamp(20px,4vw,60px)] py-2 flex flex-col gap-2 md:flex-row md:items-center md:gap-7">
          <div className="flex items-center gap-3 font-extrabold text-[1.05rem] tracking-wide whitespace-nowrap">
            <span className="grid place-items-center w-8 h-8 rounded-[10px] bg-[var(--accent)] text-[#320912] text-lg" aria-hidden>
              ⌂
            </span>
            HomeDomotic
          </div>
          <nav className="flex gap-1 overflow-x-auto scrollbar-none" aria-label="Navigation principale">
            {links.map((l) => (
              <NavLink
                key={l.to}
                to={l.to}
                end={l.end}
                className={({ isActive }) =>
                  `whitespace-nowrap px-3 py-2 rounded-[11px] font-semibold text-[0.92rem] ${
                    isActive
                      ? "bg-[#5a2739] text-[#ffe6eb] shadow-[inset_0_-3px_var(--accent)]"
                      : "text-[var(--muted)] hover:text-[var(--text)] hover:bg-[var(--surface2)]"
                  }`
                }
              >
                {l.label}
              </NavLink>
            ))}
          </nav>
        </div>
      </header>
      <main className="mx-auto max-w-[1440px] px-4 md:px-[clamp(20px,4vw,60px)] py-5 pb-16 min-w-0">
        {!signedIn ? null : null}
        <Outlet />
      </main>
    </div>
  );
}
