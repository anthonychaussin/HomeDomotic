import { useEffect, useRef, type ReactNode } from "react";

/** Panneaux ouverts (le plus récent reçoit Échap). */
const stack: object[] = [];

/** Panneau d’édition : latéral sur grand écran, plein écran en bas sur mobile. */
export function Sheet({
  title,
  subtitle,
  onClose,
  children,
  footer,
  dirty,
}: {
  title: string;
  subtitle?: string;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  /** Modifications en cours : Échap / clic à côté demandent confirmation. */
  dirty?: boolean;
}) {
  const guarded = () => {
    if (!dirty || window.confirm("Abandonner les modifications de cette étape ?")) onClose();
  };
  const close = useRef(guarded);
  useEffect(() => {
    close.current = guarded;
  });
  useEffect(() => {
    const token = {};
    stack.push(token);
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape" && stack[stack.length - 1] === token) close.current();
    };
    window.addEventListener("keydown", onKey);
    return () => {
      window.removeEventListener("keydown", onKey);
      stack.splice(stack.indexOf(token), 1);
    };
  }, []);
  return (
    <div className="fixed inset-0 z-50 flex justify-end items-end md:items-stretch bg-black/55" onMouseDown={(e) => e.target === e.currentTarget && guarded()}>
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className="w-full md:w-[34rem] max-h-[92vh] md:max-h-none md:h-full flex flex-col bg-[var(--surface)] border-l border-t md:border-t-0 border-[var(--line)] rounded-t-2xl md:rounded-none shadow-2xl"
      >
        <header className="flex items-start justify-between gap-3 p-4 border-b border-[var(--line)]">
          <div className="min-w-0">
            <h2 className="m-0 text-lg font-bold">{title}</h2>
            {subtitle ? <p className="m-0 mt-1 text-sm text-[var(--muted)]">{subtitle}</p> : null}
          </div>
          <button type="button" aria-label="Fermer" className="text-2xl leading-none text-[var(--muted)] hover:text-[var(--text)]" onClick={guarded}>
            ×
          </button>
        </header>
        <div className="flex-1 overflow-y-auto p-4">{children}</div>
        {footer ? <footer className="flex flex-wrap gap-2 justify-end p-4 border-t border-[var(--line)]">{footer}</footer> : null}
      </div>
    </div>
  );
}
