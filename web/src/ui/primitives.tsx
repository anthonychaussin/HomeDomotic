import { Button as HeroButton } from "@heroui/react";
import type { ButtonHTMLAttributes, InputHTMLAttributes, PropsWithChildren, ReactNode, SelectHTMLAttributes } from "react";

/** Thin HeroUI-backed primary control; HomeDomotic colors applied via className. */
export function HeroPrimary({ children, onPress }: { children: ReactNode; onPress?: () => void }) {
  return (
    <HeroButton className="bg-[var(--btn)] text-white min-h-11 rounded-xl" onPress={onPress}>
      {children}
    </HeroButton>
  );
}

export function Card({ children, className = "" }: PropsWithChildren<{ className?: string }>) {
  return (
    <div
      className={`rounded-[var(--radius)] border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28] p-4 shadow-[0_10px_30px_#13080d26] min-w-0 overflow-hidden ${className}`}
    >
      {children}
    </div>
  );
}

export function Btn({
  children,
  variant = "primary",
  className = "",
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: "primary" | "ghost" | "danger" }) {
  const base =
    "inline-flex items-center justify-center min-h-11 px-4 rounded-xl font-semibold disabled:opacity-50 disabled:cursor-not-allowed transition";
  const styles =
    variant === "ghost"
      ? "bg-transparent border border-[var(--line)] text-[var(--muted)] hover:bg-[var(--surface2)] hover:text-[var(--text)]"
      : variant === "danger"
        ? "bg-[#82243b] text-white hover:bg-[#a8324d]"
        : "bg-[var(--btn)] text-white hover:bg-[var(--btn-hover)]";
  return (
    <button type="button" className={`${base} ${styles} ${className}`} {...props}>
      {children}
    </button>
  );
}

export function Seg({
  options,
  value,
  onChange,
}: {
  options: { id: string; label: string }[];
  value: string;
  onChange: (id: string) => void;
}) {
  return (
    <div className="flex flex-wrap gap-1.5 mb-2.5" role="group">
      {options.map((o) => (
        <button
          key={o.id}
          type="button"
          onClick={() => onChange(o.id)}
          className={`min-h-10 px-3.5 rounded-xl border text-sm font-semibold ${
            value === o.id
              ? "bg-[var(--btn)] text-white border-transparent"
              : "bg-[#382430] text-[var(--muted)] border-[var(--line)]"
          }`}
        >
          {o.label}
        </button>
      ))}
    </div>
  );
}

export function Field({
  label,
  children,
}: {
  label: string;
  children: ReactNode;
}) {
  return (
    <label className="block mb-3 text-sm font-semibold text-[#f5dce2]">
      <span className="block mb-1.5">{label}</span>
      {children}
    </label>
  );
}

export function Input(props: InputHTMLAttributes<HTMLInputElement>) {
  return (
    <input
      {...props}
      className={`w-full min-h-11 px-3 rounded-[10px] bg-[#1e151e] border border-[#73505d] text-[var(--text)] ${props.className || ""}`}
    />
  );
}

export function Select(props: SelectHTMLAttributes<HTMLSelectElement>) {
  return (
    <select
      {...props}
      className={`w-full min-h-11 px-3 rounded-[10px] bg-[#1e151e] border border-[#73505d] text-[var(--text)] ${props.className || ""}`}
    />
  );
}

export function PageTitle({ title, children }: PropsWithChildren<{ title: string }>) {
  return (
    <header className="mb-4">
      <h1 className="m-0 text-[clamp(1.8rem,7vw,2.6rem)] tracking-[-0.04em] leading-tight font-bold">{title}</h1>
      {children}
    </header>
  );
}

export function Muted({ children }: PropsWithChildren) {
  return <p className="m-0 text-[var(--muted)] text-[0.92rem]">{children}</p>;
}
