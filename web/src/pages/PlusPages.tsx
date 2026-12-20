import { useEffect, useMemo, useState } from "react";
import { Link, Route, Routes } from "react-router-dom";
import { api, type Device } from "../lib/api";
import { useHomeData } from "../hooks/useHomeData";
import { isMetricDevice, metricProperties, metricUnit, propertyLabel } from "../lib/profiles";
import { climateCutoffLabel, ignoresClimate, parseClimatePolicy } from "../lib/climatePolicy";
import { formatTemperatureC } from "../lib/formatTemperature";
import { DEFAULT_WAKE_UP, NIGHT_DELAYS, delayLabel, parseWakeUp, wakeUpError, type WakeUp } from "../lib/wakeUp";
import { Btn, Card, Field, Input, Muted, PageTitle, Select } from "../ui/primitives";

function Back() {
  return (
    <p className="mb-2">
      <Link to="/plus" className="text-[var(--muted)] font-semibold">
        ← Plus
      </Link>
    </p>
  );
}

export function PlusHub() {
  const links = [
    { to: "/plus/mesures", title: "Mesures", desc: "Courbes jour et heure" },
    { to: "/plus/activite", title: "Activité", desc: "Timeline et journal" },
    { to: "/plus/sante", title: "Santé", desc: "Appareils hors ligne" },
    { to: "/plus/sauvegarde", title: "Sauvegarde", desc: "Exporter / restaurer" },
    { to: "/plus/reglages", title: "Réglages", desc: "Position, présence et mode nuit" },
    { to: "/plus/reseau", title: "Réseau", desc: "Téléphones sur le LAN" },
    { to: "/plus/android", title: "Android", desc: "Association locale" },
    { to: "/plus/action", title: "Action JSON", desc: "Commande manuelle" },
  ];
  return (
    <div>
      <PageTitle title="Plus" />
      <div className="grid gap-3 grid-cols-[repeat(auto-fill,minmax(min(100%,220px),1fr))]">
        {links.map((l) => (
          <Link key={l.to} to={l.to} className="block rounded-[var(--radius)] border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28] p-4 hover:border-[var(--accent)]">
            <strong className="block text-lg">{l.title}</strong>
            <span className="text-[var(--muted)] text-sm">{l.desc}</span>
          </Link>
        ))}
      </div>
    </div>
  );
}

export function PlusRoutes() {
  return (
    <Routes>
      <Route index element={<PlusHub />} />
      <Route path="mesures" element={<MetricsPage />} />
      <Route path="activite" element={<ActivityPage />} />
      <Route path="sante" element={<HealthPage />} />
      <Route path="sauvegarde" element={<BackupPage />} />
      <Route path="reglages" element={<SettingsPage />} />
      <Route path="reseau" element={<NetworkPage />} />
      <Route path="android" element={<MobilePage />} />
      <Route path="action" element={<ActionPage />} />
    </Routes>
  );
}

function MetricsPage() {
  const { devices, configs } = useHomeData();
  const climate = useMemo(() => parseClimatePolicy(configs || []), [configs]);
  const sensors = useMemo(() => devices.filter(isMetricDevice), [devices]);
  const [deviceId, setDeviceId] = useState("");
  const [property, setProperty] = useState("");
  const [hours, setHours] = useState(24);
  const [rows, setRows] = useState<{ bucketStart: string; lastValue?: number; minValue?: number; maxValue?: number; property?: string }[]>([]);
  const selected = deviceId || sensors[0]?.id || "";
  const selectedDevice = sensors.find((d) => d.id === selected) || null;
  const props = selectedDevice ? metricProperties(selectedDevice) : [];
  const activeProperty = property && props.includes(property) ? property : props[0] || "";
  const cutoffLabel = selected ? climateCutoffLabel(climate, selected) : null;

  useEffect(() => {
    if (!deviceId && sensors[0]?.id) setDeviceId(sensors[0].id);
  }, [sensors, deviceId]);

  useEffect(() => {
    if (props.length && !props.includes(property)) setProperty(props[0]);
  }, [props, property]);

  async function load() {
    if (!selected || !activeProperty) {
      setRows([]);
      return;
    }
    const data = await api<(typeof rows[number])[]>(`devices/${encodeURIComponent(selected)}/history?hours=${hours}`);
    setRows((data || []).filter((r) => !r.property || r.property === activeProperty));
  }

  useEffect(() => {
    void load();
  }, [selected, hours, activeProperty]);

  const points = useMemo(() => {
    return rows
      .map((r) => ({ t: Date.parse(r.bucketStart), v: r.lastValue ?? r.maxValue ?? r.minValue }))
      .filter((p) => Number.isFinite(p.t) && Number.isFinite(p.v as number))
      .filter((p) => !ignoresClimate(climate, selected, activeProperty, p.t)) as { t: number; v: number }[];
  }, [rows, climate, selected, activeProperty]);

  const max = Math.max(...points.map((p) => p.v), 1);
  const min = Math.min(...points.map((p) => p.v), 0);
  const unit = activeProperty ? metricUnit(activeProperty) : "";

  return (
    <div>
      <Back />
      <PageTitle title="Mesures" />
      <Card>
        {!sensors.length ? (
          <Muted>Aucun capteur de mesure disponible.</Muted>
        ) : (
          <>
            <div className="grid gap-3 sm:grid-cols-3">
              <Field label="Capteur">
                <Select
                  value={selected}
                  onChange={(e) => {
                    setDeviceId(e.target.value);
                    setProperty("");
                  }}
                >
                  {sensors.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.name}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="Mesure">
                <Select value={activeProperty} onChange={(e) => setProperty(e.target.value)}>
                  {props.map((p) => (
                    <option key={p} value={p}>
                      {propertyLabel(p)}
                      {metricUnit(p) ? ` (${metricUnit(p)})` : ""}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="Période">
                <Select value={hours} onChange={(e) => setHours(Number(e.target.value))}>
                  <option value={24}>24 h</option>
                  <option value={168}>7 jours</option>
                  <option value={720}>30 jours</option>
                </Select>
              </Field>
            </div>
            <Btn className="mt-2" onClick={load}>
              Actualiser
            </Btn>
            <p className="mt-3 mb-1 text-sm text-[var(--muted)]">
              {propertyLabel(activeProperty)}
              {unit ? ` · ${unit}` : ""}
              {cutoffLabel && (activeProperty === "temperature" || activeProperty === "humidity")
                ? ` · après ${cutoffLabel}, ces valeurs sont ignorées pour la maison`
                : ""}
            </p>
            <div className="mt-1 h-56 rounded-xl border border-[var(--line)] bg-[#1a1218] p-2 overflow-hidden">
              <svg viewBox="0 0 100 40" className="w-full h-full">
                {points.length > 1 ? (
                  <polyline
                    fill="none"
                    stroke="#7adbcb"
                    strokeWidth="0.6"
                    points={points
                      .map((p, i) => {
                        const x = (i / (points.length - 1)) * 100;
                        const y = 38 - ((p.v - min) / (max - min || 1)) * 34;
                        return `${x},${y}`;
                      })
                      .join(" ")}
                  />
                ) : (
                  <text x="50" y="20" textAnchor="middle" fill="#c9adb7" fontSize="3">
                    Aucun relevé sur cette période
                  </text>
                )}
              </svg>
            </div>
          </>
        )}
      </Card>
    </div>
  );
}

function ActivityPage() {
  const data = useHomeData();
  const [runs, setRuns] = useState<{ at?: string; name?: string; status?: string; scenarioName?: string }[]>([]);
  const [decisions, setDecisions] = useState<{ at?: string; message?: string; reason?: string }[]>([]);
  const [whatIf, setWhatIf] = useState({ scenarioId: "", time: "08:55", profile: "weekday", result: "" });

  useEffect(() => {
    api<typeof runs>("runs").then(setRuns).catch(() => setRuns([]));
    api<typeof decisions>("decisions?limit=80").then(setDecisions).catch(() => setDecisions([]));
  }, []);

  return (
    <div>
      <Back />
      <PageTitle title="Activité" />
      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <h3 className="mt-0">Timeline</h3>
          <div className="grid gap-2 max-h-80 overflow-auto">
            {runs.slice(0, 40).map((r, i) => (
              <div key={i} className="text-sm border-b border-[#3a2430] pb-2">
                <strong>{r.scenarioName || r.name || "Scénario"}</strong>
                <Muted>
                  {r.at ? new Date(r.at).toLocaleString("fr-FR") : ""} · {r.status || ""}
                </Muted>
              </div>
            ))}
            {!runs.length ? <Muted>Aucune exécution</Muted> : null}
          </div>
        </Card>
        <Card>
          <h3 className="mt-0">Pourquoi ?</h3>
          <div className="grid gap-2 max-h-80 overflow-auto">
            {decisions.slice(0, 40).map((d, i) => (
              <div key={i} className="text-sm border-b border-[#3a2430] pb-2">
                <span>{d.message || d.reason || "—"}</span>
              </div>
            ))}
            {!decisions.length ? <Muted>Aucune décision</Muted> : null}
          </div>
        </Card>
      </div>
      <Card className="mt-4">
        <h3 className="mt-0">Simulation</h3>
        <Field label="Scénario">
          <Select value={whatIf.scenarioId} onChange={(e) => setWhatIf({ ...whatIf, scenarioId: e.target.value })}>
            <option value="">—</option>
            {data.scenarios.map((s) => (
              <option key={s.id} value={s.id}>
                {String(s.data.name)}
              </option>
            ))}
          </Select>
        </Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Heure">
            <Input type="time" value={whatIf.time} onChange={(e) => setWhatIf({ ...whatIf, time: e.target.value })} />
          </Field>
          <Field label="Profil">
            <Select value={whatIf.profile} onChange={(e) => setWhatIf({ ...whatIf, profile: e.target.value })}>
              <option value="weekday">Semaine</option>
              <option value="weekend">Week-end</option>
              <option value="away">Absent</option>
            </Select>
          </Field>
        </div>
        <Btn
          onClick={async () => {
            const sc = data.scenarios.find((s) => s.id === whatIf.scenarioId);
            if (!sc) return;
            const result = await api("simulate", "POST", { scenario: sc.data, time: whatIf.time, profile: whatIf.profile });
            setWhatIf({ ...whatIf, result: JSON.stringify(result, null, 2) });
          }}
        >
          Simuler
        </Btn>
        {whatIf.result ? <pre className="mt-3 text-sm whitespace-pre-wrap text-[#ffd5dc]">{whatIf.result}</pre> : null}
      </Card>
    </div>
  );
}

function HealthPage() {
  const [health, setHealth] = useState<{
    total: number;
    offlineCount: number;
    offline: { id: string; name: string; updatedAt: string }[];
    presenceIssueCount?: number;
    presenceIssues?: { code: string; roomId: string; roomName: string; detail: string; severity?: string }[];
    location?: string;
  } | null>(null);
  useEffect(() => {
    api<typeof health>("health/devices").then(setHealth);
  }, []);
  return (
    <div>
      <Back />
      <PageTitle title="Santé" />
      <Card>
        <strong className="text-sm">Pièce courante</strong>
        <Muted>{health?.location ?? "Lecture…"}</Muted>
      </Card>
      <Card className="mt-3">
        <Muted>
          {health ? `${health.offlineCount} hors ligne / ${health.total}` : "Lecture…"}
        </Muted>
        <div className="grid gap-2 mt-3">
          {(health?.offline || []).map((d) => (
            <div key={d.id} className="text-sm">
              <strong>{d.name}</strong>
              <Muted>{new Date(d.updatedAt).toLocaleString("fr-FR")}</Muted>
            </div>
          ))}
          {health && !health.offlineCount ? <Muted>Tous les appareils sont en ligne</Muted> : null}
        </div>
      </Card>
      <Card className="mt-3">
        <strong className="text-sm">Présence / extinction auto</strong>
        <Muted>
          {health
            ? `${health.presenceIssueCount ?? 0} signalement(s) (pièce sans radar, hors scénario, capteur muet…)`
            : "Lecture…"}
        </Muted>
        <div className="grid gap-2 mt-3">
          {(health?.presenceIssues || [])
            .filter((i) => i.severity !== "info")
            .map((i, idx) => (
              <div key={`${i.roomId}-${i.code}-${idx}`} className="text-sm">
                <strong>{i.roomName}</strong>
                <Muted>
                  {i.code} — {i.detail}
                </Muted>
              </div>
            ))}
          {health && !(health.presenceIssueCount ?? 0) ? (
            <Muted>Aucune anomalie bloquante d’extinction présence</Muted>
          ) : null}
        </div>
      </Card>
    </div>
  );
}

function BackupPage() {
  const [status, setStatus] = useState("");
  return (
    <div>
      <Back />
      <PageTitle title="Sauvegarde" />
      <Card className="grid gap-3">
        <Btn
          onClick={async () => {
            const data = await api("backup/config");
            const blob = new Blob([JSON.stringify(data, null, 2)], { type: "application/json" });
            const a = document.createElement("a");
            a.href = URL.createObjectURL(blob);
            a.download = "homedomotic-config.json";
            a.click();
            setStatus("Export téléchargé");
          }}
        >
          Exporter
        </Btn>
        <Field label="Fichier JSON">
          <Input
            type="file"
            accept="application/json,.json"
            onChange={async (e) => {
              const file = e.target.files?.[0];
              if (!file) return;
              const text = await file.text();
              const body = JSON.parse(text);
              const res = await api<{ restored: number }>("backup/config", "POST", body);
              setStatus(`${res.restored} éléments restaurés`);
            }}
          />
        </Field>
        <Muted>{status}</Muted>
      </Card>
    </div>
  );
}

function SettingsPage() {
  const data = useHomeData();
  const settings = data.settings?.data || {};
  const [lat, setLat] = useState(String(settings.latitude ?? ""));
  const [lon, setLon] = useState(String(settings.longitude ?? ""));
  const [tz, setTz] = useState(String(settings.timeZone || "Europe/Berlin"));
  const [mode, setMode] = useState(String(data.mode?.data.value || "home"));
  const [exDate, setExDate] = useState("");
  const [exProfile, setExProfile] = useState("weekday");
  const [msg, setMsg] = useState("");
  const [weather, setWeather] = useState("");

  useEffect(() => {
    setLat(String(data.settings?.data.latitude ?? ""));
    setLon(String(data.settings?.data.longitude ?? ""));
    setTz(String(data.settings?.data.timeZone || "Europe/Berlin"));
    setMode(String(data.mode?.data.value || "home"));
  }, [data.settings, data.mode]);

  useEffect(() => {
    api("facts/weather")
      .then((raw) => {
        const f = raw as { value?: { temperature_2m?: number; relative_humidity_2m?: number } };
        const w = f?.value;
        if (!w) return setWeather("");
        const parts = [];
        if (w.temperature_2m != null) parts.push(`${formatTemperatureC(Number(w.temperature_2m))} °C`);
        if (w.relative_humidity_2m != null) parts.push(`${w.relative_humidity_2m} %`);
        setWeather(parts.join(" · "));
      })
      .catch(() => setWeather(""));
  }, []);

  async function saveLocation() {
    const latitude = Number(lat),
      longitude = Number(lon);
    const payload = { ...(data.settings?.data || {}), latitude, longitude, timeZone: tz };
    if (data.settings) await api(`config/${data.settings.id}`, "PUT", { kind: "settings", data: payload });
    else await api("config", "POST", { kind: "settings", data: payload });
    setMsg("Position enregistrée");
    data.refresh();
  }

  return (
    <div>
      <Back />
      <PageTitle title="Réglages" />
      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <h3 className="mt-0">Position</h3>
          <Btn
            onClick={() => {
              navigator.geolocation.getCurrentPosition((pos) => {
                setLat(pos.coords.latitude.toFixed(5));
                setLon(pos.coords.longitude.toFixed(5));
                setTz(Intl.DateTimeFormat().resolvedOptions().timeZone || tz);
              });
            }}
          >
            Utiliser cet appareil
          </Btn>
          <Field label="Latitude">
            <Input value={lat} onChange={(e) => setLat(e.target.value)} />
          </Field>
          <Field label="Longitude">
            <Input value={lon} onChange={(e) => setLon(e.target.value)} />
          </Field>
          <Field label="Fuseau">
            <Input value={tz} onChange={(e) => setTz(e.target.value)} />
          </Field>
          <Btn onClick={saveLocation}>Enregistrer</Btn>
          <Muted>{weather || msg}</Muted>
        </Card>
        <Card>
          <h3 className="mt-0">Présence</h3>
          <Field label="Mode">
            <Select value={mode} onChange={(e) => setMode(e.target.value)}>
              <option value="home">Présent</option>
              <option value="away">Absent</option>
              <option value="vacation">Vacances</option>
            </Select>
          </Field>
          <Btn
            onClick={async () => {
              if (data.mode) await api(`config/${data.mode.id}`, "PUT", { kind: "mode", data: { value: mode } });
              else await api("config", "POST", { kind: "mode", data: { value: mode } });
              setMsg("Mode enregistré");
              data.refresh();
            }}
          >
            Enregistrer le mode
          </Btn>
          <h4 className="mt-5">Exception journée</h4>
          <Field label="Date">
            <Input type="date" value={exDate} onChange={(e) => setExDate(e.target.value)} />
          </Field>
          <Field label="Profil">
            <Select value={exProfile} onChange={(e) => setExProfile(e.target.value)}>
              <option value="weekday">Semaine</option>
              <option value="weekend">Week-end</option>
              <option value="away">Absent</option>
            </Select>
          </Field>
          <Btn
            onClick={async () => {
              await api("config", "POST", { kind: "schedule_exception", data: { date: exDate, profile: exProfile } });
              data.refresh();
            }}
          >
            Ajouter
          </Btn>
          <div className="mt-3 grid gap-2">
            {data.exceptions.map((ex) => (
              <div key={ex.id} className="flex justify-between gap-2 text-sm">
                <span>
                  {String(ex.data.date)} · {String(ex.data.profile)}
                </span>
                <Btn variant="danger" className="min-h-9 px-2" onClick={() => api(`config/${ex.id}`, "DELETE").then(data.refresh)}>
                  Supprimer
                </Btn>
              </div>
            ))}
          </div>
        </Card>
        <WakeUpCard key={JSON.stringify(settings.wakeUp ?? null)} data={data} />
      </div>
    </div>
  );
}

function WakeUpCard({ data }: { data: ReturnType<typeof useHomeData> }) {
  const saved = parseWakeUp(data.settings?.data);
  const [draft, setDraft] = useState<WakeUp>(saved);
  const [failure, setFailure] = useState("");
  const error = wakeUpError(draft);
  const changed = JSON.stringify(draft) !== JSON.stringify(saved);
  const delays = [...new Set([...NIGHT_DELAYS, saved.minNightMinutes])].sort((a, b) => a - b);

  async function save() {
    const body = { kind: "settings", data: { ...(data.settings?.data || {}), wakeUp: draft } };
    try {
      if (data.settings) await api(`config/${data.settings.id}`, "PUT", body);
      else await api("config", "POST", body);
      setFailure("");
      data.refresh();
    } catch (e) {
      setFailure(e instanceof Error ? e.message : "Enregistrement impossible.");
    }
  }

  return (
    <Card>
      <h3 className="mt-0">Mode nuit</h3>
      <div className="mb-3">
        <Muted>
          Le mode nuit s’arrête quand un volet s’ouvre ou que quelqu’un bouge hors de la chambre, dans cette plage horaire.
        </Muted>
      </div>
      <div className="grid gap-3 grid-cols-2">
        <Field label="À partir de">
          <Input type="time" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
        </Field>
        <Field label="Jusqu’à">
          <Input type="time" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
        </Field>
      </div>
      <Field label="Délai après « Bonne nuit » pendant lequel vos allées et venues ne comptent pas">
        <Select value={draft.minNightMinutes} onChange={(e) => setDraft({ ...draft, minNightMinutes: Number(e.target.value) })}>
          {delays.map((m) => (
            <option key={m} value={m}>
              {delayLabel(m)}
            </option>
          ))}
        </Select>
      </Field>
      <div className="flex flex-wrap gap-2 mb-2">
        <Btn onClick={save} disabled={!!error || !changed || data.loading}>
          Enregistrer
        </Btn>
        <Btn variant="ghost" onClick={() => setDraft(DEFAULT_WAKE_UP)}>
          Valeurs d’origine
        </Btn>
      </div>
      <Muted>{error || failure || (changed ? "Modifications non enregistrées" : "Réglages enregistrés")}</Muted>
    </Card>
  );
}

function NetworkPage() {
  const data = useHomeData();
  const [name, setName] = useState("");
  const [ip, setIp] = useState("");
  const [mac, setMac] = useState("");
  const [delay, setDelay] = useState(15);
  const [discovered, setDiscovered] = useState("");

  useEffect(() => {
    api("facts/network.discovered")
      .then((raw) => {
        const f = raw as { value?: unknown };
        setDiscovered(JSON.stringify(f?.value ?? f, null, 2));
      })
      .catch(() => setDiscovered(""));
  }, []);

  return (
    <div>
      <Back />
      <PageTitle title="Réseau" />
      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <Field label="Nom">
            <Input value={name} onChange={(e) => setName(e.target.value)} />
          </Field>
          <Field label="IPv4">
            <Input value={ip} onChange={(e) => setIp(e.target.value)} />
          </Field>
          <Field label="MAC">
            <Input value={mac} onChange={(e) => setMac(e.target.value)} />
          </Field>
          <Field label="Délai d’absence (min)">
            <Input type="number" value={delay} onChange={(e) => setDelay(Number(e.target.value))} />
          </Field>
          <Btn
            onClick={async () => {
              await api("config", "POST", { kind: "network_device", data: { name, ip, mac: mac.toLowerCase(), absenceMinutes: delay } });
              data.refresh();
            }}
          >
            Suivre
          </Btn>
          {discovered ? <pre className="mt-3 text-xs whitespace-pre-wrap text-[var(--muted)]">{discovered}</pre> : null}
        </Card>
        <Card>
          <h3 className="mt-0">Suivis</h3>
          {data.networkDevices.map((n) => (
            <div key={n.id} className="flex justify-between gap-2 text-sm mb-2">
              <span>
                {String(n.data.name)} · {String(n.data.ip)}
              </span>
              <Btn variant="danger" className="min-h-9 px-2" onClick={() => api(`config/${n.id}`, "DELETE").then(data.refresh)}>
                Retirer
              </Btn>
            </div>
          ))}
          {!data.networkDevices.length ? <Muted>Aucun appareil suivi</Muted> : null}
        </Card>
      </div>
    </div>
  );
}

function MobilePage() {
  const [info, setInfo] = useState("");
  const [clients, setClients] = useState<{ id: string; createdAt?: string }[]>([]);
  async function refreshClients() {
    try {
      setClients(await api("mobile/clients"));
    } catch {
      setClients([]);
    }
  }
  useEffect(() => {
    void refreshClients();
  }, []);
  return (
    <div>
      <Back />
      <PageTitle title="Android" />
      <Card>
        <Btn
          onClick={async () => {
            const res = await api<{ code: string; expiresInSeconds: number }>("mobile/pair/open", "POST", {});
            setInfo(`Code ${res.code} · ${res.expiresInSeconds}s`);
            void refreshClients();
          }}
        >
          Créer un code (5 min)
        </Btn>
        <Muted>{info}</Muted>
        <div className="mt-4 grid gap-2">
          {clients.map((c) => (
            <div key={c.id} className="flex justify-between gap-2 text-sm">
              <span>{c.id.slice(0, 8)}…</span>
              <Btn variant="danger" className="min-h-9 px-2" onClick={() => api(`mobile/clients/${c.id}`, "DELETE").then(refreshClients)}>
                Révoquer
              </Btn>
            </div>
          ))}
        </div>
      </Card>
    </div>
  );
}

function ActionPage() {
  const { devices } = useHomeData();
  const [deviceId, setDeviceId] = useState("");
  const [property, setProperty] = useState("state");
  const [value, setValue] = useState('"ON"');
  const [msg, setMsg] = useState("");
  return (
    <div>
      <Back />
      <PageTitle title="Action JSON" />
      <Card className="max-w-xl">
        <Field label="Appareil">
          <Select value={deviceId || devices[0]?.id || ""} onChange={(e) => setDeviceId(e.target.value)}>
            {devices.map((d: Device) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </Select>
        </Field>
        <Field label="Propriété">
          <Input value={property} onChange={(e) => setProperty(e.target.value)} />
        </Field>
        <Field label="Valeur JSON">
          <Input value={value} onChange={(e) => setValue(e.target.value)} />
        </Field>
        <Btn
          onClick={async () => {
            try {
              await api("actions", "POST", { deviceId: deviceId || devices[0]?.id, property, value: JSON.parse(value) });
              setMsg("Commande publiée");
            } catch (e) {
              setMsg(e instanceof Error ? e.message : "Erreur");
            }
          }}
        >
          Exécuter
        </Btn>
        <Muted>{msg}</Muted>
      </Card>
    </div>
  );
}
