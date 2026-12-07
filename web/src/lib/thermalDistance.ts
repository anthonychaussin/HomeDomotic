// Convex portions of the floor plan. The bedroom spans both sides of y=26.
type Zone = "bath" | "entry" | "living" | "bedNorth" | "bedSouth";
type Point = { x: number; y: number };

function zoneAt({ x, y }: Point): Zone | undefined {
  if (x < 18 || y < 5 || x >= 78 || y >= 70) return;
  if (y >= 40) return x < 66 ? "living" : undefined;
  if (y < 26) return x < 47 ? "bath" : "bedNorth";
  return x < 40 ? "entry" : "bedSouth";
}

type Portal = Point & { zones: Zone[] };
const portals: Portal[] = [];
function opening(y: number, left: number, right: number, zones: Zone[]) {
  for (let x = left; x <= right; x++) portals.push({ x, y, zones });
}

// Open spans in maison.svg. The last span is inside the L-shaped bedroom.
opening(26, 29, 35, ["bath", "entry"]);
opening(40, 29, 36, ["entry", "living"]);
opening(40, 58, 64, ["living", "bedSouth"]);
opening(26, 47, 78, ["bedNorth", "bedSouth"]);

const length = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.y - b.y);
const routes = portals.map(a => portals.map(b =>
  a.zones.some(z => b.zones.includes(z)) ? length(a, b) : Infinity
));
for (let k = 0; k < portals.length; k++) {
  for (let i = 0; i < portals.length; i++) {
    for (let j = 0; j < portals.length; j++) {
      routes[i][j] = Math.min(routes[i][j], routes[i][k] + routes[k][j]);
    }
  }
}

export function distanceFrom(source: Point) {
  const origin = zoneAt(source);
  const approach = portals.map((_, j) => Math.min(...portals.map((p, i) =>
    origin && p.zones.includes(origin) ? length(source, p) + routes[i][j] : Infinity
  )));
  return (target: Point) => {
    const zone = zoneAt(target);
    if (!origin || !zone) return Infinity;
    if (origin === zone) return length(source, target);
    let shortest = Infinity;
    for (let i = 0; i < portals.length; i++) {
      if (portals[i].zones.includes(zone)) {
        shortest = Math.min(shortest, approach[i] + length(portals[i], target));
      }
    }
    return shortest;
  };
}
