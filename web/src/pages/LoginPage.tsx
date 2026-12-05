import { useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import { api, setLocalKey } from "../lib/api";
import { Btn, Card, Field, Input, PageTitle } from "../ui/primitives";

export function LoginPage() {
  const [key, setKey] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const nav = useNavigate();

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError("");
    setLocalKey(key.trim());
    try {
      await api("status");
      nav("/", { replace: true });
    } catch (err) {
      setLocalKey("");
      setError(err instanceof Error ? err.message : "Connexion impossible");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="max-w-md mx-auto mt-8">
      <PageTitle title="Maison" />
      <Card>
        <form onSubmit={onSubmit} className="grid gap-3">
          <Field label="Clé d’accès locale">
            <Input
              type="password"
              autoComplete="off"
              value={key}
              onChange={(e) => setKey(e.target.value)}
              placeholder="Clé du Pi"
              required
            />
          </Field>
          {error ? <p className="m-0 text-[var(--danger)] text-sm">{error}</p> : null}
          <Btn type="submit" disabled={busy || key.trim().length < 8}>
            {busy ? "Connexion…" : "Se connecter"}
          </Btn>
        </form>
      </Card>
    </div>
  );
}
