// Convex portions of the floor plan. The bedroom spans both sides of y=26.
type Zone = "bath" | "entry" | "living" | "bedNorth" | "bedSouth";
export type Point = { x: number; y: number };

/** Portes intérieures pilotables (hors passage L de la chambre, toujours ouvert). */
export type InteriorDoorId = "bath-entry" | "entry-living" | "living-bed";

export const INTERIOR_DOORS: {
  id: InteriorDoorId;
  label: string;
  between: string;
  x: number;
  y: number;
}[] = [
  { id: "bath-entry", label: "Porte salle de bains", between: "Salle de bains ↔ Entrée", x: 32, y: 26 },
  { id: "entry-living", label: "Porte séjour", between: "Entrée ↔ Séjour", x: 32.5, y: 40 },
  { id: "living-bed", label: "Porte chambre", between: "Séjour ↔ Chambre", x: 61, y: 40 },
];

function zoneAt({ x, y }: Point): Zone | undefined {
  if (x < 18 || y < 5 || x >= 78 || y >= 70) return;
  if (y >= 40) return x < 66 ? "living" : undefined;
  if (y < 26) return x < 47 ? "bath" : "bedNorth";
  return x < 40 ? "entry" : "bedSouth";
}

type Portal = Point & { zones: Zone[]; doorId: InteriorDoorId | null };
const portals: Portal[] = [];
function opening(y: number, left: number, right: number, zones: Zone[], doorId: InteriorDoorId | null = null) {
  for (let x = left; x <= right; x++) portals.push({ x, y, zones, doorId });
}

// Open spans in maison.svg. The last span is inside the L-shaped bedroom (always open).
opening(26, 29, 35, ["bath", "entry"], "bath-entry");
opening(40, 29, 36, ["entry", "living"], "entry-living");
opening(40, 58, 64, ["living", "bedSouth"], "living-bed");
opening(26, 47, 78, ["bedNorth", "bedSouth"], null);

function buildRoutes(active: Portal[]) {
  const n = active.length;
  const length = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y);
  const routes = active.map((a) =>
    active.map((b) => (a.zones.some((z) => b.zones.includes(z)) ? length(a, b) : Infinity))
  );
  for (let k = 0; k < n; k++) {
    for (let i = 0; i < n; i++) {
      for (let j = 0; j < n; j++) {
        routes[i][j] = Math.min(routes[i][j], routes[i][k] + routes[k][j]);
      }
    }
  }
  return { active, routes, length };
}

/** Distance de parcours ; portes absentes de `openDoors` = fermées (isolent les pièces). */
export function distanceFrom(source: Point, openDoors?: ReadonlySet<string>) {
  const active = portals.filter((p) => !p.doorId || !openDoors || openDoors.has(p.doorId));
  const { routes, length } = buildRoutes(active);
  const origin = zoneAt(source);
  const approach = active.map((_, j) =>
    Math.min(
      ...active.map((p, i) =>
        origin && p.zones.includes(origin) ? length(source, p) + routes[i][j] : Infinity
      )
    )
  );
  return (target: Point) => {
    const zone = zoneAt(target);
    if (!origin || !zone) return Infinity;
    if (origin === zone) return length(source, target);
    let shortest = Infinity;
    for (let i = 0; i < active.length; i++) {
      if (active[i].zones.includes(zone)) {
        shortest = Math.min(shortest, approach[i] + length(active[i], target));
      }
    }
    return shortest;
  };
}
