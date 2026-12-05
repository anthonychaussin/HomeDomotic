using System.Text.Json;
namespace HomeDomotic.Domain;

public record Preset(string Id, string Title, string Description, JsonElement Parameters, JsonElement Template, int Version = 1);

public static class PresetCatalog
{
    public static IReadOnlyList<Preset> All { get; } = [
        Create("arrival","Retour si sombre","Allumer une pièce quand le téléphone revient et que la luminosité est basse.",
            """[{"name":"phone","label":"Téléphone suivi","type":"network"},{"name":"sensor","label":"Capteur de luminosité","type":"device"},{"name":"lux","label":"Seuil en lux","type":"number","default":30},{"name":"room","label":"Pièce à éclairer","type":"room"}]""",
            """{"schemaVersion":1,"name":"Retour si sombre","enabled":true,"trigger":{"kind":"network.enter","networkDeviceId":"{{phone}}"},"conditions":{"all":[{"kind":"device.value","deviceId":"{{sensor}}","property":"illuminance","operator":"lt","value":"{{lux}}"}]},"actions":[{"kind":"mode.set","value":"home"},{"kind":"room.lights","roomId":"{{room}}","state":"ON"}]}"""),
        Create("departure","Départ de la maison","Éteindre toutes les lumières après l'absence confirmée du téléphone.",
            """[{"name":"phone","label":"Téléphone suivi","type":"network"}]""",
            """{"schemaVersion":1,"name":"Départ de la maison","enabled":true,"trigger":{"kind":"network.leave","networkDeviceId":"{{phone}}"},"conditions":{"all":[]},"actions":[{"kind":"home.lights.off"},{"kind":"mode.set","value":"away"}]}"""),
        Create("wake","Réveil lumineux","Augmenter progressivement la luminosité selon le profil du jour.",
            """[{"name":"profile","label":"Profil","type":"profile"},{"name":"time","label":"Heure HH:mm","type":"time","default":"07:00"},{"name":"light","label":"Ampoule de chambre","type":"device"},{"name":"minutes","label":"Durée en minutes","type":"number","default":30},{"name":"brightness","label":"Luminosité finale 0–254","type":"number","default":200}]""",
            """{"schemaVersion":1,"name":"Réveil lumineux","enabled":true,"trigger":{"kind":"clock.at","time":"{{time}}","profile":"{{profile}}"},"conditions":{"not":{"kind":"mode","value":"away"}},"actions":[{"kind":"light.ramp","deviceId":"{{light}}","from":0,"to":"{{brightness}}","minutes":"{{minutes}}"}]}"""),
        Create("sun_shutters","Volets au lever du soleil","Ouvrir les volets d'une pièce au lever du soleil.",
            """[{"name":"room","label":"Pièce","type":"room"}]""",
            """{"schemaVersion":1,"name":"Volets au lever du soleil","enabled":false,"trigger":{"kind":"sunrise","offsetMinutes":0},"conditions":{"not":{"kind":"mode","value":"away"}},"actions":[{"kind":"room.shutters","roomId":"{{room}}","state":"OPEN"}]}"""),
        Create("bedroom_shutters","Volets de chambre après réveil","Attendre une détection dans le salon après le lever du soleil.",
            """[{"name":"sensor","label":"Capteur du salon","type":"device"},{"name":"room","label":"Chambre","type":"room"}]""",
            """{"schemaVersion":1,"name":"Volets de chambre après réveil","enabled":false,"trigger":{"kind":"device.changed","deviceId":"{{sensor}}","property":"occupancy","operator":"eq","value":true},"conditions":{"all":[{"kind":"sun.after"},{"not":{"kind":"mode","value":"away"}}]},"actions":[{"kind":"room.shutters","roomId":"{{room}}","state":"OPEN"}]}"""),
        Create("heating","Chauffage selon la météo","Préparer une consigne météo ; activer après association du chauffage.",
            """[{"name":"heater","label":"Contrôleur de chauffage","type":"device"},{"name":"sensor","label":"Capteur intérieur","type":"device"},{"name":"outside","label":"Seuil extérieur °C","type":"number","default":5},{"name":"target","label":"Consigne intérieure °C","type":"number","default":20},{"name":"inertia","label":"Minutes de chauffe par degré","type":"number","default":45},{"name":"outdoorPenalty","label":"Minutes ajoutées par degré sous 20 °C dehors","type":"number","default":2},{"name":"desiredTime","label":"Heure souhaitée HH:mm","type":"time","default":"07:00"}]""",
            """{"schemaVersion":1,"name":"Chauffage selon la météo","enabled":false,"thermalPlan":{"indoorSensorId":"{{sensor}}","targetC":"{{target}}","minutesPerDegree":"{{inertia}}","outdoorPenaltyMinutesPerDegree":"{{outdoorPenalty}}","desiredTime":"{{desiredTime}}"},"trigger":{"kind":"weather.updated"},"conditions":{"all":[{"kind":"weather.value","property":"temperature_2m","operator":"lt","value":"{{outside}}"}]},"actions":[{"kind":"device.set","deviceId":"{{heater}}","property":"occupied_heating_setpoint","value":"{{target}}"}]}""")
    ];
    private static Preset Create(string id, string title, string description, string parameters, string template) =>
        new(id, title, description, JsonDocument.Parse(parameters).RootElement.Clone(), JsonDocument.Parse(template).RootElement.Clone());
}

